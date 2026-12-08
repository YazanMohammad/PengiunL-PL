using PenguinLauncher.Models;
using PenguinLauncher.Services.Storage;

namespace PenguinLauncher.Services.LibrarySync;

public sealed class LibrarySyncService(JsonStorageService storageService, LibraryStore store, IEnumerable<IPlatformLibraryClient> clients)
{
    private readonly JsonStorageService storage = storageService.BindLibraryStore(store);
    private readonly SemaphoreSlim mutations = new(1, 1);
    private long publishedRevision;

    private IPlatformLibraryClient Client(Platform platform) => clients.FirstOrDefault(client => client.Platform == platform)
        ?? throw new LibrarySyncException("Library linking is not available for this platform.");

    private static Account FindAccount(AppState state, string accountId) =>
        state.Accounts.SingleOrDefault(account => string.Equals(account.Id, accountId, StringComparison.OrdinalIgnoreCase))
        ?? throw new LibrarySyncException("The account profile is unavailable.");

    private async Task<Account> AccountAsync(string accountId) => FindAccount(await storage.LoadAsync(), accountId);

    private static bool SameIdentity(Account account, StoredAccountLibrary library) =>
        account.Platform == library.Snapshot.Platform &&
        string.Equals(account.PlatformUserId, library.Snapshot.PlatformUserId, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(account.Id, library.Snapshot.AccountId, StringComparison.OrdinalIgnoreCase);

    private static bool Bound(Account account, StoredAccountLibrary library, LibraryBinding binding) =>
        SameIdentity(account, library) &&
        (!binding.Managed || binding.LinkId is not null && binding.LinkId == library.Snapshot.LinkId);

    private async Task<StoredAccountLibrary?> ReadForAccountAsync(Account account, CancellationToken cancellationToken)
    {
        var saved = await store.ReadAsync(account.Id, cancellationToken);
        if (saved is null || SameIdentity(account, saved)) return saved;
        // Once a mismatch is observed, persist revocation even if its HTTP request disconnects.
        await mutations.WaitAsync(CancellationToken.None);
        try { await RevokeMismatchUnderLockAsync(account, saved); }
        finally { mutations.Release(); }
        return null;
    }

    private Task RevokeMismatchUnderLockAsync(Account account, StoredAccountLibrary observed) => storage.WithStateAsync(async state =>
    {
        var latest = FindAccount(state, account.Id);
        // The caller may have captured an old profile before a newer identity was authorized.
        if (latest.Platform != account.Platform || !string.Equals(latest.PlatformUserId, account.PlatformUserId, StringComparison.OrdinalIgnoreCase)) return 0;
        var current = await store.ReadAsync(account.Id);
        // A queued stale reader must never revoke a newly authorized generation.
        if (current is null || current.Snapshot.LinkId != observed.Snapshot.LinkId || SameIdentity(account, current)) return 0;
        await SetBindingUnderStateLockAsync(account.Id, null);
        await store.PruneAsync(account.Id);
        return 0;
    });

    public async Task<LibraryLinkInfo> GetLinkInfoAsync(string accountId)
    {
        var account = await AccountAsync(accountId);
        try { await ReadForAccountAsync(account, CancellationToken.None); }
        catch (LibrarySyncException) { /* Instructions must remain available for corrupt-library recovery. */ }
        return Client(account.Platform).GetLinkInfo();
    }

    public async Task<IReadOnlyList<LibraryStatus>> GetStatusesAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var revision = Interlocked.Read(ref publishedRevision);
            var identityRevision = storage.IdentityRevision;
            var result = await ReadStatusesAsync(cancellationToken);
            if (await ReadRevisionUnchangedAsync(revision, identityRevision, cancellationToken)) return result;
        }
    }

    private async Task<IReadOnlyList<LibraryStatus>> ReadStatusesAsync(CancellationToken cancellationToken)
    {
        var state = await storage.LoadAsync();
        var accounts = state.Accounts.ToArray();
        var result = new List<LibraryStatus>();
        foreach (var account in accounts)
        {
            StoredAccountLibrary? library;
            try { library = await ReadForAccountAsync(account, cancellationToken); }
            catch (LibrarySyncException) { library = null; }
            if (!clients.Any(client => client.Platform == account.Platform)) continue;
            result.Add(library is not null && Bound(account, library, await store.ReadBindingAsync(account.Id, cancellationToken))
                ? Status(library.Snapshot)
                : new LibraryStatus(account.Id, account.Platform, false, null, 0));
        }
        return result;
    }

    public Task<LibraryStatus> LinkAsync(string accountId, string credential, CancellationToken cancellationToken = default) =>
        UpdateAsync(accountId, credential, cancellationToken);

    public Task<LibraryStatus> SyncAsync(string accountId, CancellationToken cancellationToken = default) =>
        UpdateAsync(accountId, null, cancellationToken);

    private async Task<LibraryStatus> UpdateAsync(string accountId, string? suppliedCredential, CancellationToken cancellationToken)
    {
        await mutations.WaitAsync(cancellationToken);
        try
        {
            var starting = await storage.WithStateAsync(state => Task.FromResult(
                (Account: FindAccount(state, accountId), Version: storage.AccountIdentityVersion(accountId))), cancellationToken);
            var account = starting.Account;
            StoredAccountLibrary? previous;
            try { previous = await store.ReadAsync(account.Id, cancellationToken); }
            catch (LibrarySyncException) { previous = null; }
            if (previous is not null && !SameIdentity(account, previous)) await RevokeMismatchUnderLockAsync(account, previous);
            await PruneAsync(account.Id);
            var client = Client(account.Platform);
            LibraryCredential credential;
            string linkId = Guid.NewGuid().ToString("N");
            if (suppliedCredential is not null)
            {
                if (string.IsNullOrWhiteSpace(suppliedCredential) || suppliedCredential.Length > 16384)
                    throw new LibrarySyncException("A platform authorization is required.");
                credential = await client.LinkAsync(account.PlatformUserId, suppliedCredential, cancellationToken);
            }
            else
            {
                var saved = await store.ReadAsync(account.Id, cancellationToken);
                if (saved is null || !Bound(account, saved, await store.ReadBindingAsync(account.Id, cancellationToken))) throw new LibrarySyncException("Link this profile's library first.");
                credential = saved.Credential;

            }
            if (credential.Platform != account.Platform) throw new LibrarySyncException(LibraryHttp.Failure);
            LibraryHttp.Match(credential.PlatformUserId, account.PlatformUserId);
            var fetched = await client.FetchLibraryAsync(credential, cancellationToken);
            if (fetched.Credential.Platform != account.Platform) throw new LibrarySyncException(LibraryHttp.Failure);
            LibraryHttp.Match(fetched.Credential.PlatformUserId, account.PlatformUserId);
            var current = await AccountAsync(account.Id);
            if (current.Platform != account.Platform || !string.Equals(current.PlatformUserId, account.PlatformUserId, StringComparison.OrdinalIgnoreCase))
            {
                if (previous is not null) await RevokeMismatchUnderLockAsync(current, previous);
                throw new LibrarySyncException("The account profile changed. Link it again.");
            }
            cancellationToken.ThrowIfCancellationRequested();
            var snapshot = new AccountLibrarySnapshot(account.Id, account.Platform, account.PlatformUserId, DateTimeOffset.UtcNow, fetched.Games.ToList(), linkId);
            await store.SaveAsync(account.Id, fetched.Credential, snapshot, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var status = await storage.WithStateAsync(async state =>
            {
                var latest = FindAccount(state, account.Id);
                if (storage.AccountIdentityVersion(account.Id) != starting.Version || latest.Platform != account.Platform ||
                    !string.Equals(latest.PlatformUserId, account.PlatformUserId, StringComparison.OrdinalIgnoreCase))
                    throw new LibrarySyncException("The account profile changed. Link it again.");
                await SetBindingUnderStateLockAsync(account.Id, linkId);
                return Status(snapshot);
            }, cancellationToken);
            await PruneAsync(account.Id);
            return status;
        }
        catch
        {
            // A platform failure/cancellation must not bypass identity-change revocation.
            StoredAccountLibrary? published;
            try { published = await store.ReadAsync(accountId); }
            catch (LibrarySyncException) { published = null; }
            if (published is not null)
            {
                var state = await storage.LoadAsync();
                var current = state.Accounts.SingleOrDefault(account => string.Equals(account.Id, accountId, StringComparison.OrdinalIgnoreCase));
                if (current is null)
                {
                    await SetBindingAsync(accountId, null);
                    await PruneAsync(accountId);
                }
                else await RevokeMismatchUnderLockAsync(current, published);
            }
            throw;
        }
        finally { mutations.Release(); }
    }

    public async Task UnlinkAsync(string accountId, CancellationToken cancellationToken = default)
    {
        await mutations.WaitAsync(cancellationToken);
        try
        {
            await SetBindingAsync(accountId, null);
            // Revocation is committed; locked files are retryable housekeeping, not a failed unlink.
            await PruneAsync(accountId);
        }
        finally { mutations.Release(); }
    }

    /// <summary>Keep profile deletion ordered with linking so a delayed fetch cannot recreate its protected library.</summary>
    public async Task<bool> RemoveProfileAsync(string accountId, Func<Task<bool>> remove, CancellationToken cancellationToken = default)
    {
        await mutations.WaitAsync(cancellationToken);
        try
        {
            var previous = await storage.WithStateAsync(async _ =>
                (Binding: await SetBindingUnderStateLockAsync(accountId, null), Version: storage.AccountIdentityVersion(accountId)));
            bool removed;
            try { removed = await remove(); }
            catch
            {
                await RestoreBindingAsync(accountId, previous.Binding, previous.Version);
                throw;
            }
            if (!removed)
            {
                await RestoreBindingAsync(accountId, previous.Binding, previous.Version);
                return false;
            }
            // Revocation is committed; locked files are retryable housekeeping, not a failed unlink.
            await PruneAsync(accountId);
            return true;
        }
        finally { mutations.Release(); }
    }

    public async Task<List<Game>> ApplyAsync(IReadOnlyList<Game> games, IReadOnlyList<Account> accounts, CancellationToken cancellationToken = default)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var revision = Interlocked.Read(ref publishedRevision);
            var identityRevision = storage.IdentityRevision;
            var result = await ProjectAsync(games, accounts, cancellationToken);
            // Discard a mixed read spanning any publication, revocation, or rollback.
            if (await ReadRevisionUnchangedAsync(revision, identityRevision, cancellationToken)) return result;
        }
    }

    private Task<bool> ReadRevisionUnchangedAsync(long revision, long identityRevision, CancellationToken cancellationToken) =>
        // Fence the final check with writers: their pointer write and revision increment must both finish first.
        storage.WithStateLockAsync(() => Task.FromResult(revision == Interlocked.Read(ref publishedRevision) &&
            identityRevision == storage.IdentityRevision), cancellationToken);

    private async Task<List<Game>> ProjectAsync(IReadOnlyList<Game> games, IReadOnlyList<Account> accounts, CancellationToken cancellationToken)
    {
        var bindings = new Dictionary<string, LibraryBinding>(StringComparer.OrdinalIgnoreCase);
        foreach (var account in accounts) bindings[account.Id] = await store.ReadBindingAsync(account.Id, cancellationToken);
        var result = games.Select(game => game with
        {
            AssociatedAccountIds = accounts.Where(account => account.Platform == game.Platform &&
                !bindings[account.Id].Managed &&
                game.AssociatedAccountIds.Contains(account.Id, StringComparer.OrdinalIgnoreCase)).Select(account => account.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
        }).ToList();
        foreach (var account in accounts)
        {
            StoredAccountLibrary? saved;
            try { saved = await ReadForAccountAsync(account, cancellationToken); }
            catch (LibrarySyncException)
            {
                // Corrupt authenticated data must not revive weaker cached ownership.
                RemoveOwner(result, account.Id);
                continue;
            }
            if (saved is null)
            {
                if (bindings[account.Id].Managed || (await store.ReadBindingAsync(account.Id, cancellationToken)).Managed)
                    RemoveOwner(result, account.Id);
                continue;
            }
            RemoveOwner(result, account.Id);
            if (!Bound(account, saved, bindings[account.Id])) continue;
            foreach (var entry in saved.Snapshot.Games)
            {
                var prefix = account.Platform.ToString().ToLowerInvariant() + "_";
                var index = result.FindIndex(game => game.Platform == account.Platform &&
                    (string.Equals(game.PlatformGameId, entry.PlatformGameId, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(game.Id, prefix + entry.PlatformGameId, StringComparison.OrdinalIgnoreCase) ||
                     entry.AlternateIds?.Contains(game.PlatformGameId, StringComparer.OrdinalIgnoreCase) == true));
                if (index < 0)
                {
                    result.Add(new Game(prefix + entry.PlatformGameId, entry.Name, account.Platform, "", entry.LaunchUri,
                        entry.CoverImageUrl, entry.BackgroundImageUrl, [account.Id], IsInstalled: false)
                    { PlatformGameId = entry.PlatformGameId });
                    continue;
                }
                var game = result[index];
                result[index] = game with
                {
                    Name = entry.Name,
                    CoverImageUrl = entry.CoverImageUrl ?? game.CoverImageUrl,
                    BackgroundImageUrl = entry.BackgroundImageUrl ?? game.BackgroundImageUrl,
                    AssociatedAccountIds = game.AssociatedAccountIds.Append(account.Id).Distinct(StringComparer.OrdinalIgnoreCase).ToList()
                };
            }
        }
        return result;
    }

    private Task<LibraryBinding> SetBindingAsync(string accountId, string? linkId) =>
        storage.WithStateAsync(_ => SetBindingUnderStateLockAsync(accountId, linkId));

    private Task PruneAsync(string accountId) => storage.WithStateLockAsync(async () =>
    {
        await store.PruneAsync(accountId);
        return 0;
    });

    private async Task<LibraryBinding> SetBindingUnderStateLockAsync(string accountId, string? linkId)
    {
        var previous = await store.ReadBindingAsync(accountId);
        await store.WriteBindingAsync(accountId, new(true, linkId));
        Interlocked.Increment(ref publishedRevision);
        return previous;
    }

    private Task RestoreBindingAsync(string accountId, LibraryBinding previous, long expectedVersion) => storage.WithStateAsync(async _ =>
    {
        if (storage.AccountIdentityVersion(accountId) != expectedVersion) return 0;
        await store.WriteBindingAsync(accountId, previous);
        Interlocked.Increment(ref publishedRevision);
        return 0;
    });

    private static void RemoveOwner(List<Game> games, string accountId)
    {
        for (var i = 0; i < games.Count; i++) games[i] = games[i] with
        { AssociatedAccountIds = games[i].AssociatedAccountIds.Where(id => !string.Equals(id, accountId, StringComparison.OrdinalIgnoreCase)).ToList() };
    }

    private static LibraryStatus Status(AccountLibrarySnapshot snapshot) => new(snapshot.AccountId, snapshot.Platform, true, snapshot.LastSyncedAtUtc, snapshot.Games.Count);
}
