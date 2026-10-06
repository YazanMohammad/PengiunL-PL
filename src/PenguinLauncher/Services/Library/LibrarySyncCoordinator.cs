using System.Collections.Immutable;
using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Services.Library;

public sealed class LibrarySyncCoordinator(ILibrarySnapshotStore store, IStoredAccountCatalog catalog,
    IEnumerable<ILibraryProvider> providers, TimeProvider clock) : IHostedService, IAsyncDisposable
{
    private readonly ImmutableArray<ILibraryProvider> providers = providers.ToImmutableArray();
    // Workers never acquire administration. Store transactions alone serialize
    // snapshot publication with durable generation invalidation.
    private readonly SemaphoreSlim administration = new(1, 1);
    private readonly SemaphoreSlim slots = new(LibrarySyncPolicy.MaximumConcurrentBindings);
    private readonly object gate = new();
    private readonly Dictionary<string, LibraryOperation> operations = [];
    private readonly Dictionary<string, Work> active = [];
    private readonly HashSet<Task> workers = [];
    private readonly Queue<string> finished = [];
    private bool stopped;
    private bool started;

    private sealed class Work(LibraryBinding binding, ILibraryProvider provider, LibraryOperation operation)
    {
        public LibraryBinding Binding { get; } = binding;
        public ILibraryProvider Provider { get; } = provider;
        public LibraryOperation Operation { get; } = operation;
        public CancellationTokenSource Cancellation { get; } = new();
        public Task Task { get; set; } = Task.CompletedTask;
        public Task<LibraryPage>? Outstanding { get; set; }
        public int Retries { get; set; }
    }

    public async Task<LibraryOperation> StartSyncAsync(string accountId, CancellationToken ct)
    {
        await administration.WaitAsync(ct);
        try
        {
            if (stopped) throw new LibraryOperationException("coordinator_stopped");
            var accounts = await catalog.ReadAsync(ct);
            var account = accounts.FirstOrDefault(a => string.Equals(a.Id, accountId, StringComparison.OrdinalIgnoreCase)) ?? throw new LibraryOperationException("account_not_found");
            var d = (await store.ReadAsync(ct)).Document;
            var binding = d.Bindings.FirstOrDefault(b => string.Equals(b.AppAccountId, account.Id, StringComparison.OrdinalIgnoreCase) && b.Platform == account.Platform && b.State == BindingState.Connected);
            var provider = binding is null ? null : FindProvider(binding);
            if (binding is not null && provider is null) throw new LibraryOperationException("provider_unavailable");
            if (binding is null)
                throw new LibraryOperationException(providers.Any(p => p.Capabilities.Platform == account.Platform && p.Capabilities.SupportsSync) ? "connection_required" : "provider_unavailable");
            lock (gate)
            {
                if (active.TryGetValue(binding.Id, out var existing))
                {
                    if (operations.TryGetValue(existing.Operation.Id, out var current) && current.FinishedAt is null) return current;
                    throw new LibraryOperationException("sync_draining");
                }
            }
            var operation = new LibraryOperation(Guid.NewGuid().ToString("N"), account.Id, LibraryOperationStates.Pending, clock.GetUtcNow(), null, null);
            await store.UpdateAsync(async (latest, token) =>
            {
                await CheckBindingAsync(latest, binding, token);
                return SetHealth(latest, binding.Id, h => h with { ActiveOperationId = operation.Id, LastAttemptAt = operation.StartedAt, LastFailureCode = null });
            }, ct);
            var work = new Work(binding, provider!, operation);
            lock (gate)
            {
                operations.Add(operation.Id, operation);
                active.Add(binding.Id, work);
                workers.RemoveWhere(task => task.IsCompleted);
                // Ownership precedes execution and shutdown collection.
                work.Task = Task.Run(() => RunAsync(work));
                workers.Add(work.Task);
            }
            return operation;
        }
        finally { administration.Release(); }
    }

    public LibraryOperation? GetOperation(string operationId) { lock (gate) return operations.GetValueOrDefault(operationId); }

    private async Task RunAsync(Work work)
    {
        var remaining = LibrarySyncPolicy.OverallDeadline - (clock.GetUtcNow() - work.Operation.StartedAt);
        using var deadline = new CancellationTokenSource(remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero, clock);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(work.Cancellation.Token, deadline.Token);
        var ownsSlot = false;
        string? failure = null;
        var state = LibraryOperationStates.Succeeded;
        try
        {
            if (remaining <= TimeSpan.Zero) throw new LibraryOperationException("sync_timeout");
            await slots.WaitAsync(linked.Token);
            ownsSlot = true;
            lock (gate) operations[work.Operation.Id] = work.Operation with { State = LibraryOperationStates.Running };
            var (games, revision) = await StageAsync(work, linked.Token);
            await store.UpdateAsync(async (d, ct) =>
            {
                await CheckBindingAsync(d, work.Binding, ct);
                var merged = d.Games.ToDictionary(g => g.Key);
                foreach (var game in games)
                {
                    if (merged.TryGetValue(game.Key, out var old) && old.PublicId != game.PublicId) throw new LibraryOperationException("product_conflict");
                    merged[game.Key] = old is null ? game : ReconcileGame(old, game);
                }
                if (merged.Values.Select(g => g.PublicId).Distinct(StringComparer.Ordinal).Count() != merged.Count) throw new LibraryOperationException("product_conflict");
                var now = clock.GetUtcNow();
                var result = d with
                {
                    Games = merged.Values.ToImmutableArray(),
                    Memberships = d.Memberships.Where(m => m.BindingId != work.Binding.Id).Concat(games.Select(game =>
                        new LibraryMembership(game.Key, work.Binding.AppAccountId, work.Binding.Id, work.Binding.Subject,
                            MembershipEvidence.AuthenticatedLibrary, now, revision))).ToImmutableArray()
                };
                return SetHealth(result, work.Binding.Id, h => h with { ActiveOperationId = null, LastSuccessAt = now, LastFailureCode = null });
            }, linked.Token);
        }
        catch (Exception error)
        {
            failure = error switch
            {
                LibraryProviderException p => p.Code,
                LibraryOperationException o => o.Code,
                LibraryStoreException s => s.Code,
                LegacyStateReadException l => l.Code,
                OperationCanceledException => work.Cancellation.IsCancellationRequested ? "sync_cancelled" : "sync_timeout",
                _ => "sync_failed"
            };
            state = work.Cancellation.IsCancellationRequested || failure == "binding_changed" ? LibraryOperationStates.Cancelled : LibraryOperationStates.Failed;
        }
        finally
        {
            lock (gate)
            {
                operations[work.Operation.Id] = work.Operation with { State = state, FinishedAt = clock.GetUtcNow(), FailureCode = failure };
                finished.Enqueue(work.Operation.Id);
                while (finished.Count > LibrarySyncPolicy.RetainedFinishedOperations) operations.Remove(finished.Dequeue());
                if (failure is null && (work.Outstanding is null || work.Outstanding.IsCompleted)) active.Remove(work.Binding.Id);
            }
            // Logical completion must not wait for storage cleanup. Keep binding
            // ownership and the physical slot until cleanup and draining finish.
            if (failure is not null)
            {
                try
                {
                    await store.UpdateAsync((d, _) => ValueTask.FromResult(
                        d.Bindings.Contains(work.Binding) && d.Health.Any(h => h.BindingId == work.Binding.Id && h.ActiveOperationId == work.Operation.Id)
                            ? SetHealth(d, work.Binding.Id, h => h with { ActiveOperationId = null, LastFailureCode = failure }) : d), default);
                }
                catch { /* Failure remains truthful even when health persistence fails. */ }
            }
            // Cancellation-ignoring providers retain physical capacity and binding
            // exclusion until their result/fault has been observed.
            if (work.Outstanding is not null) { try { await work.Outstanding; } catch { } }
            lock (gate)
            {
                if (active.GetValueOrDefault(work.Binding.Id) == work) active.Remove(work.Binding.Id);
            }
            if (ownsSlot) slots.Release();
            work.Cancellation.Dispose();
        }
    }

    private async Task<(ImmutableArray<LibraryGame> Games, string Revision)> StageAsync(Work work, CancellationToken ct)
    {
        var games = new Dictionary<GameKey, LibraryGame>();
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        string? revision = null;
        do
        {
            var page = await ReadPageAsync(work, cursor, ct);
            ct.ThrowIfCancellationRequested();
            if (page is null || page.Products.IsDefault || page.ParsedBytes < 0 || string.IsNullOrWhiteSpace(page.SourceRevision)) throw new LibraryOperationException("page_invalid");
            if (page.ParsedBytes > LibrarySyncPolicy.MaximumParsedPageBytes) throw new LibraryOperationException("page_too_large");
            if (page.AuthenticatedSubject != work.Binding.Subject) throw new LibraryOperationException("subject_mismatch");
            if (revision is not null && revision != page.SourceRevision) throw new LibraryOperationException("revision_changed");
            revision = page.SourceRevision;
            if (page.NextCursor is not null && (page.IsComplete || string.IsNullOrWhiteSpace(page.NextCursor) || !cursors.Add(page.NextCursor))) throw new LibraryOperationException("pagination_invalid");
            if (page.NextCursor is null && !page.IsComplete) throw new LibraryOperationException("incomplete_snapshot");
            foreach (var game in page.Products)
            {
                if (game is null || game.Key is null || game.Key.Platform != work.Binding.Platform || string.IsNullOrWhiteSpace(game.Key.ProductId)
                    || string.IsNullOrWhiteSpace(game.PublicId) || game.Name is null || game.PlatformGameId is null) throw new LibraryOperationException("page_invalid");
                if (games.TryGetValue(game.Key, out var previous) && previous != game) throw new LibraryOperationException("product_conflict");
                games[game.Key] = game;
                if (games.Count > LibrarySyncPolicy.MaximumProducts) throw new LibraryOperationException("product_limit");
            }
            cursor = page.NextCursor;
        } while (cursor is not null);
        return (games.Values.ToImmutableArray(), revision!);
    }

    private async Task<LibraryPage> ReadPageAsync(Work work, string? cursor, CancellationToken ct)
    {
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            using var deadline = new CancellationTokenSource(LibrarySyncPolicy.ProviderCallDeadline, clock);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
            try
            {
                work.Outstanding = work.Provider.ReadPageAsync(work.Binding, cursor, linked.Token);
                var page = await work.Outstanding.WaitAsync(linked.Token);
                work.Outstanding = null;
                return page;
            }
            catch (OperationCanceledException) when (deadline.IsCancellationRequested && !ct.IsCancellationRequested)
            { throw new LibraryOperationException("provider_timeout"); }
            catch (LibraryProviderException error) when (error.IsTransient && error.Code != "authentication_required" && work.Retries < LibrarySyncPolicy.MaximumRetries)
            {
                work.Outstanding = null;
                var delay = error.RetryAfter ?? TimeSpan.FromMilliseconds(250 * (1 << work.Retries));
                work.Retries++;
                if (delay < TimeSpan.Zero) throw new LibraryOperationException("page_invalid");
                var remaining = LibrarySyncPolicy.OverallDeadline - (clock.GetUtcNow() - work.Operation.StartedAt);
                if (remaining <= TimeSpan.Zero) throw new LibraryOperationException("sync_timeout");
                await Task.Delay(delay < remaining ? delay : remaining, clock, ct);
            }
        }
    }

    private async ValueTask CheckBindingAsync(LibraryDocument d, LibraryBinding binding, CancellationToken ct)
    {
        var accounts = await catalog.ReadAsync(ct);
        if (binding.State != BindingState.Connected || !d.Bindings.Contains(binding)
            || !accounts.Any(a => string.Equals(a.Id, binding.AppAccountId, StringComparison.OrdinalIgnoreCase) && a.Platform == binding.Platform)) throw new LibraryOperationException("binding_changed");
    }

    private static LibraryDocument SetHealth(LibraryDocument d, string bindingId, Func<LibraryHealth, LibraryHealth> update) => d with
    {
        Health = d.Health.Where(h => h.BindingId != bindingId).Append(update(d.Health.FirstOrDefault(h => h.BindingId == bindingId)
            ?? new LibraryHealth(bindingId, null, null, null, null))).ToImmutableArray()
    };

    private static LibraryGame ReconcileGame(LibraryGame previous, LibraryGame incoming)
    {
        // Action validation belongs to its URI; a sparse or untrusted action
        // cannot erase an established validated action or inherit its trust.
        var preserveAction = string.IsNullOrWhiteSpace(incoming.LaunchUri)
            || (!incoming.InstallActionValidated && previous.InstallActionValidated && !string.IsNullOrWhiteSpace(previous.LaunchUri));
        return incoming with
        {
            CoverImageUrl = string.IsNullOrWhiteSpace(incoming.CoverImageUrl) ? previous.CoverImageUrl : incoming.CoverImageUrl,
            BackgroundImageUrl = string.IsNullOrWhiteSpace(incoming.BackgroundImageUrl) ? previous.BackgroundImageUrl : incoming.BackgroundImageUrl,
            PlatformGameId = string.IsNullOrWhiteSpace(incoming.PlatformGameId) ? previous.PlatformGameId : incoming.PlatformGameId,
            LaunchUri = preserveAction ? previous.LaunchUri : incoming.LaunchUri,
            InstallActionValidated = preserveAction ? previous.InstallActionValidated : incoming.InstallActionValidated
        };
    }

    private ILibraryProvider? FindProvider(LibraryBinding binding) => providers.FirstOrDefault(p =>
        p.Capabilities.SupportsSync && p.Capabilities.ProviderId == binding.ProviderId && p.Capabilities.Platform == binding.Platform);

    public async Task DisconnectAsync(string accountId, CancellationToken ct)
    {
        Work[] cancelled;
        await administration.WaitAsync(ct);
        try
        {
            if (!(await catalog.ReadAsync(ct)).Any(a => string.Equals(a.Id, accountId, StringComparison.OrdinalIgnoreCase))) throw new LibraryOperationException("account_not_found");
            await store.UpdateAsync((d, _) =>
            {
                var ids = d.Bindings.Where(b => string.Equals(b.AppAccountId, accountId, StringComparison.OrdinalIgnoreCase) && b.State != BindingState.Disconnected).Select(b => b.Id).ToHashSet();
                return ValueTask.FromResult(ids.Count == 0 ? d : d with
                {
                    Bindings = d.Bindings.Select(b => ids.Contains(b.Id) ? b with { State = BindingState.Disconnected, Generation = checked(b.Generation + 1) } : b).ToImmutableArray(),
                    Health = d.Health.Select(h => ids.Contains(h.BindingId) ? h with { ActiveOperationId = null } : h).ToImmutableArray()
                });
            }, ct);
            // Cancellation follows successful durable invalidation, even if the
            // requesting client cancelled immediately after replacement.
            lock (gate) cancelled = active.Values.Where(w => string.Equals(w.Binding.AppAccountId, accountId, StringComparison.OrdinalIgnoreCase)).ToArray();
        }
        finally { administration.Release(); }
        foreach (var work in cancelled) Cancel(work);
    }

    public async Task<LibraryStatus> GetStatusAsync(CancellationToken ct)
    {
        var accounts = await catalog.ReadAsync(ct);
        var read = await store.ReadAsync(ct);
        var statuses = ImmutableArray.CreateBuilder<LibraryAccountStatus>();
        foreach (var account in accounts)
        {
            var binding = read.Document.Bindings.FirstOrDefault(b => string.Equals(b.AppAccountId, account.Id, StringComparison.OrdinalIgnoreCase) && b.Platform == account.Platform && b.State == BindingState.Connected)
                ?? read.Document.Bindings.FirstOrDefault(b => string.Equals(b.AppAccountId, account.Id, StringComparison.OrdinalIgnoreCase) && b.Platform == account.Platform);
            var health = read.Document.Health.FirstOrDefault(h => h.BindingId == binding?.Id);
            if (health?.ActiveOperationId is not null)
            {
                var operation = GetOperation(health.ActiveOperationId);
                if (operation?.State == LibraryOperationStates.Succeeded)
                    // Success is published only after durable health commit. A
                    // crossed read needs one fresh snapshot, outside the gate.
                    health = (await store.ReadAsync(ct)).Document.Health.FirstOrDefault(h => h.BindingId == binding?.Id);
                else if (operation is null || operation.FinishedAt is not null)
                    health = health with { ActiveOperationId = null, LastFailureCode = operation?.FailureCode ?? "sync_interrupted" };
            }
            var canSync = binding?.State == BindingState.Connected && FindProvider(binding) is not null;
            var source = binding?.State == BindingState.Disconnected ? LibrarySources.Disconnected
                : health?.ActiveOperationId is not null ? LibrarySources.Syncing
                : health?.LastFailureCode is not null ? LibrarySources.RefreshFailed
                : binding is not null && !canSync ? LibrarySources.ProviderUnavailable
                : health?.LastSuccessAt is not null ? LibrarySources.Cached : LibrarySources.LocalOnly;
            statuses.Add(new LibraryAccountStatus(account.Id, source, canSync, health?.LastAttemptAt, health?.LastSuccessAt, health?.LastFailureCode));
        }
        return new(providers.Select(p => p.Capabilities).ToImmutableArray(), statuses.ToImmutable(), read.WarningCode);
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await administration.WaitAsync(cancellationToken);
        try
        {
            if (started) return;
            if (stopped) throw new LibraryOperationException("coordinator_stopped");
            await store.UpdateAsync((d, _) => ValueTask.FromResult(d.Health.Any(h => h.ActiveOperationId is not null) ? d with
            {
                Health = d.Health.Select(h => h.ActiveOperationId is null ? h : h with { ActiveOperationId = null, LastFailureCode = "sync_interrupted" }).ToImmutableArray()
            } : d), cancellationToken);
            started = true;
        }
        finally { administration.Release(); }
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task[] tasks;
        Work[] cancelled;
        await administration.WaitAsync(CancellationToken.None);
        try
        {
            stopped = true;
            lock (gate)
            {
                cancelled = active.Values.ToArray();
                tasks = workers.ToArray();
            }
        }
        finally { administration.Release(); }
        foreach (var work in cancelled) Cancel(work);
        await Task.WhenAll(tasks).WaitAsync(cancellationToken);
    }

    private static void Cancel(Work work)
    {
        try { work.Cancellation.Cancel(); }
        catch (AggregateException) { /* Provider callbacks cannot break lifecycle ownership. */ }
        catch (ObjectDisposedException) { /* Worker finished after the cancellation snapshot. */ }
    }

    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None);
}
