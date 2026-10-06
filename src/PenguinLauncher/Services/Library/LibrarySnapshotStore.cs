using System.Text.Json;
using System.Text.Json.Serialization;
using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Services.Library;

public sealed class LibrarySnapshotStore : ILibrarySnapshotStore, IAsyncDisposable
{
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly string root;
    private readonly string primaryPath;
    private readonly string backupPath;
    private readonly string lockPath;
    private readonly ILibraryFileSystem fileSystem;
    private readonly TimeProvider timeProvider;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly object lifetimeGate = new();
    private readonly TaskCompletionSource drained = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int activeCalls;
    private Task? disposal;

    public LibrarySnapshotStore(string root, ILibraryFileSystem fileSystem, TimeProvider timeProvider)
    {
        if (!Path.IsPathFullyQualified(root)) throw new ArgumentException("An absolute library root is required.", nameof(root));
        this.root = Path.GetFullPath(root);
        this.fileSystem = fileSystem;
        this.timeProvider = timeProvider;
        primaryPath = Path.Combine(this.root, "library-v1.json");
        backupPath = Path.Combine(this.root, "library-v1.backup.json");
        lockPath = Path.Combine(this.root, "library-v1.lock");
    }

    public Task<LibraryStoreRead> ReadAsync(CancellationToken cancellationToken) => ExecuteAsync(null, cancellationToken);

    public Task<LibraryStoreRead> UpdateAsync(Func<LibraryDocument, CancellationToken, ValueTask<LibraryDocument>> update,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        return ExecuteAsync(update, cancellationToken);
    }

    private async Task<LibraryStoreRead> ExecuteAsync(Func<LibraryDocument, CancellationToken, ValueTask<LibraryDocument>>? update,
        CancellationToken ct)
    {
        lock (lifetimeGate)
        {
            ObjectDisposedException.ThrowIf(disposal is not null, this);
            activeCalls++;
        }
        var gateHeld = false;
        IAsyncDisposable? heldLock = null;
        try
        {
            heldLock = await AcquireAsync(ct);
            gateHeld = true;
            var (read, primaryIsValid) = await ReadLatestAsync(ct);
            if (update is null) return read;
            var next = await update(read.Document, ct);
            ct.ThrowIfCancellationRequested();
            if (ReferenceEquals(next, read.Document)) return read;
            if (next is null || next.SchemaVersion != read.Document.SchemaVersion || next.Revision != read.Document.Revision)
                throw new LibraryStoreException("storage_corrupt");
            Validate(next);
            if (next.Revision == long.MaxValue) throw new LibraryStoreException("storage_corrupt");
            next = next with { Revision = next.Revision + 1 };
            // Detach before the irreversible commit so post-commit work cannot invalidate the result.
            var bytes = JsonSerializer.SerializeToUtf8Bytes(next, JsonOptions);
            var detached = JsonSerializer.Deserialize<LibraryDocument>(bytes, JsonOptions)!;
            string? stagedPath = null;
            try
            {
                stagedPath = await fileSystem.WriteStagedAsync(root, bytes, ct);
                ct.ThrowIfCancellationRequested();
                await fileSystem.CommitAsync(stagedPath, primaryPath, backupPath, primaryIsValid, ct);
                // Cancellation after replacement cannot undo the durable result.
                return new(detached, null);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                throw new LibraryStoreException("storage_write_failed");
            }
            finally
            {
                if (stagedPath is not null)
                {
                    try { fileSystem.DeleteStaged(stagedPath); }
                    catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        finally
        {
            if (heldLock is not null)
            {
                try { await heldLock.DisposeAsync(); }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
            }
            if (gateHeld) gate.Release();
            lock (lifetimeGate)
            {
                activeCalls--;
                if (activeCalls == 0 && disposal is not null) drained.TrySetResult();
            }
        }
    }

    private async Task<IAsyncDisposable> AcquireAsync(CancellationToken ct)
    {
        using var deadline = new CancellationTokenSource(LockTimeout, timeProvider);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, deadline.Token);
        var acquiredGate = false;
        var started = timeProvider.GetTimestamp();
        try
        {
            await gate.WaitAsync(linked.Token);
            acquiredGate = true;
            var remaining = LockTimeout - timeProvider.GetElapsedTime(started);
            if (remaining <= TimeSpan.Zero) throw new LibraryStoreException("storage_busy");
            return await fileSystem.AcquireLockAsync(lockPath, remaining, linked.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            if (acquiredGate) gate.Release();
            throw new LibraryStoreException("storage_busy");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (acquiredGate) gate.Release();
            throw new LibraryStoreException("storage_read_failed");
        }
        catch
        {
            if (acquiredGate) gate.Release();
            throw;
        }
    }

    private async Task<(LibraryStoreRead Read, bool PrimaryIsValid)> ReadLatestAsync(CancellationToken ct)
    {
        try
        {
            var primary = await fileSystem.ReadAsync(primaryPath, ct);
            var document = Parse(primary);
            if (document is not null) return (new(document, null), true);
            var backup = await fileSystem.ReadAsync(backupPath, ct);
            document = Parse(backup);
            if (document is not null) return (new(document, "recovered_backup"), false);
            if (primary is null && backup is null) return (new(LibraryDocument.Empty with { }, null), false);
            throw new LibraryStoreException("storage_corrupt");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new LibraryStoreException("storage_read_failed");
        }
    }

    private static LibraryDocument? Parse(byte[]? bytes)
    {
        if (bytes is null) return null;
        try
        {
            // Inspect version before schema-specific deserialization or fallback to backup.
            using var json = JsonDocument.Parse(bytes);
            if (json.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var property in json.RootElement.EnumerateObject())
                if (property.Name.Equals("schemaVersion", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.Number && property.Value.TryGetInt32(out var schema) && schema > 1)
                    throw new LibraryStoreException("schema_unsupported");
            var document = JsonSerializer.Deserialize<LibraryDocument>(bytes, JsonOptions);
            Validate(document);
            return document;
        }
        catch (JsonException) { return null; }
        catch (LibraryStoreException error) when (error.Code == "storage_corrupt") { return null; }
    }

    private static void Validate(LibraryDocument? document)
    {
        static void Require(bool condition)
        {
            if (!condition) throw new LibraryStoreException("storage_corrupt");
        }
        static bool Text(string? value) => !string.IsNullOrWhiteSpace(value);
        static bool ValidKey(GameKey? key) => key is not null && Enum.IsDefined(key.Platform) && Text(key.ProductId);
        static bool Utc(DateTimeOffset? value) => value is null || value.Value.Offset == TimeSpan.Zero;

        Require(document is not null);
        Require(document!.SchemaVersion == 1 && document.Revision >= 0);
        Require(!document.Games.IsDefault && !document.Installations.IsDefault && !document.Memberships.IsDefault
            && !document.Bindings.IsDefault && !document.Health.IsDefault);
        var keys = new HashSet<GameKey>();
        var publicIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var game in document.Games)
        {
            Require(game is not null && ValidKey(game.Key) && Text(game.PublicId) && game.Name is not null && game.PlatformGameId is not null);
            Require(keys.Add(game!.Key) && publicIds.Add(game.PublicId));
        }
        var installations = new HashSet<GameKey>();
        foreach (var installation in document.Installations)
        {
            Require(installation is not null && ValidKey(installation.Key) && keys.Contains(installation.Key)
                && installation.InstallPath is not null && Enum.IsDefined(installation.Status) && Utc(installation.ObservedAt));
            Require(installations.Add(installation!.Key));
        }
        var bindings = new Dictionary<string, LibraryBinding>(StringComparer.Ordinal);
        foreach (var binding in document.Bindings)
        {
            Require(binding is not null && Text(binding.Id) && Text(binding.AppAccountId) && Enum.IsDefined(binding.Platform)
                && Text(binding.ProviderId) && Text(binding.Subject) && binding.Generation >= 0 && Enum.IsDefined(binding.State));
            Require(bindings.TryAdd(binding!.Id, binding));
        }
        var memberships = new HashSet<(GameKey, string, MembershipEvidence)>();
        foreach (var membership in document.Memberships)
        {
            Require(membership is not null && ValidKey(membership.Key) && keys.Contains(membership.Key)
                && Text(membership.AppAccountId) && Enum.IsDefined(membership.Evidence)
                && Utc(membership.ObservedAt) && membership.SourceRevision is not null);
            Require(memberships.Add((membership!.Key, membership.AppAccountId.ToUpperInvariant(), membership.Evidence)));
            if (membership.Evidence == MembershipEvidence.Inferred)
                Require(membership.BindingId is null && membership.Subject is null);
            else
            {
                Require(Text(membership.BindingId) && bindings.ContainsKey(membership.BindingId!));
                var binding = bindings[membership.BindingId!];
                Require(binding.Platform == membership.Key.Platform && binding.Subject == membership.Subject
                    && string.Equals(binding.AppAccountId, membership.AppAccountId, StringComparison.OrdinalIgnoreCase));
            }
        }
        var healthIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var health in document.Health)
        {
            Require(health is not null && Text(health.BindingId) && bindings.ContainsKey(health.BindingId)
                && Utc(health.LastAttemptAt) && Utc(health.LastSuccessAt));
            Require(healthIds.Add(health!.BindingId));
        }
    }

    public ValueTask DisposeAsync()
    {
        lock (lifetimeGate)
        {
            if (disposal is not null) return new(disposal);
            if (activeCalls == 0) drained.TrySetResult();
            disposal = DrainAsync();
            return new(disposal);
        }
    }

    private async Task DrainAsync()
    {
        await drained.Task;
        gate.Dispose();
    }
}
