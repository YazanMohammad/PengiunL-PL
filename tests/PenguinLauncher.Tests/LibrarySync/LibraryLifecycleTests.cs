using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Logging.Abstractions;
using PenguinLauncher.Models;
using PenguinLauncher.Services.AccountSwapper;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Services.LibrarySync;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.LibrarySync;

public class LibraryLifecycleTests
{
    [Fact]
    public async Task RepeatedSyncKeepsOnlyThePublishedGeneration()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        for (var i = 0; i < 8; i++)
        {
            await c.Service.SyncAsync(c.Account.Id);
            var binding = await c.Store.ReadBindingAsync(c.Account.Id);
            var file = Assert.Single(Directory.GetFiles(Path.Combine(directory.RootPath, "protected"), "*.protected"));
            Assert.EndsWith("." + binding.LinkId + ".protected", file);
            Assert.Equal("synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
        }
    }

    [Fact]
    public async Task RecoveryPrunesAbandonedGenerationsEvenWhenTheNextFetchFails()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        var previous = await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var published = Assert.Single(Directory.GetFiles(Path.Combine(directory.RootPath, "protected"), "*.protected"));
        for (var i = 0; i < 3; i++)
        {
            await c.Store.SaveAsync(c.Account.Id, new(Platform.Steam, c.Account.PlatformUserId, "unpublished-synthetic-key"),
                new(c.Account.Id, Platform.Steam, c.Account.PlatformUserId, DateTimeOffset.UtcNow,
                    [new("200", "Unpublished title")], Guid.NewGuid().ToString("N")));
        }
        c.Client.Fail = true;
        var restarted = new LibrarySyncService(c.Storage, c.Store, [c.Client]);
        await Assert.ThrowsAsync<LibrarySyncException>(() => restarted.SyncAsync(c.Account.Id));
        Assert.Equal(published, Assert.Single(Directory.GetFiles(Path.Combine(directory.RootPath, "protected"), "*.protected")));
        Assert.Equal(previous, Assert.Single(await restarted.GetStatusesAsync()));
        Assert.Equal("old-synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
    }

    [Fact]
    public async Task RecoveryRemovesAbandonedTemporaryWritesWithoutDeletingUnrelatedFiles()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        var previous = await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        var root = Path.Combine(directory.RootPath, "protected");
        var bindingPath = Assert.Single(Directory.GetFiles(root, "*.binding"));
        var key = Path.GetFileNameWithoutExtension(bindingPath);
        var scopedTemporary = Path.Combine(root, key + "." + Guid.NewGuid().ToString("N") + ".tmp");
        var legacyTemporary = Path.Combine(root, Guid.NewGuid().ToString("N") + ".tmp");
        var unrelated = Path.Combine(root, "unrelated.tmp");
        await File.WriteAllTextAsync(scopedTemporary, "synthetic-interrupted-ciphertext");
        await File.WriteAllTextAsync(legacyTemporary, "synthetic-legacy-interrupted-ciphertext");
        await File.WriteAllTextAsync(unrelated, "unrelated-file");
        c.Client.Fail = true;
        await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.SyncAsync(c.Account.Id));
        Assert.False(File.Exists(scopedTemporary));
        Assert.False(File.Exists(legacyTemporary));
        Assert.Equal("unrelated-file", await File.ReadAllTextAsync(unrelated));
        Assert.Equal(previous, Assert.Single(await c.Service.GetStatusesAsync()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RevocationCleansAbandonedTemporaryAuthorizationWrites(bool removeProfile)
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        var root = Path.Combine(directory.RootPath, "protected");
        var bindingPath = Assert.Single(Directory.GetFiles(root, "*.binding"));
        var staging = Path.Combine(root, Path.GetFileNameWithoutExtension(bindingPath) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        await File.WriteAllTextAsync(staging, "synthetic-abandoned-authorization-ciphertext");
        if (removeProfile) Assert.True(await c.Service.RemoveProfileAsync(c.Account.Id, () => Task.FromResult(true)));
        else await c.Service.UnlinkAsync(c.Account.Id);
        Assert.False(File.Exists(staging));
        Assert.Empty(Directory.GetFiles(root, "*.protected"));
        Assert.True((await c.Store.ReadBindingAsync(c.Account.Id)).Managed);
        Assert.Null(await c.Store.ReadAsync(c.Account.Id));
    }

    [Fact]
    public async Task RestartBeforePublishingStagedGenerationKeepsLastSuccessfulLibrary()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        var previous = await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var unpublished = new AccountLibrarySnapshot(c.Account.Id, Platform.Steam, c.Account.PlatformUserId,
            DateTimeOffset.UtcNow, [new("200", "Unpublished title")], Guid.NewGuid().ToString("N"));
        await c.Store.SaveAsync(c.Account.Id, new(Platform.Steam, c.Account.PlatformUserId, "new-synthetic-key"), unpublished);
        var restarted = new LibrarySyncService(c.Storage, c.Store, [c.Client]);
        Assert.Equal(previous, Assert.Single(await restarted.GetStatusesAsync()));
        Assert.Equal("old-synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
    }

    [Fact]
    public async Task StaleStateSaveCannotReactivateDeletedProfilesEncryptedAuthorization()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        var statePath = Path.Combine(directory.RootPath, "state", "state.json");
        var staleState = await File.ReadAllTextAsync(statePath);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        var snapshotPath = Directory.GetFiles(Path.Combine(directory.RootPath, "protected"), "*.protected").Single();
        var snapshot = await File.ReadAllBytesAsync(snapshotPath);
        await c.Service.RemoveProfileAsync(c.Account.Id, () => Task.FromResult(true));
        await File.WriteAllTextAsync(statePath, staleState);
        await File.WriteAllBytesAsync(snapshotPath, snapshot);
        Assert.False(Assert.Single(await c.Service.GetStatusesAsync()).IsLinked);
        await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.SyncAsync(c.Account.Id));
    }

    [Fact]
    public async Task UnlinkCannotReviveWeakOwnershipDisprovedByAuthenticatedSnapshot()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        c.Client.Libraries[c.Account.PlatformUserId] = [];
        var basis = new Game("steam_100", "Not owned", Platform.Steam, "", null, null, null, [c.Account.Id]) { PlatformGameId = "100" };
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        Assert.Empty(Assert.Single(await c.Service.ApplyAsync([basis], [c.Account])).AssociatedAccountIds);
        await c.Service.UnlinkAsync(c.Account.Id);
        Assert.Empty(Assert.Single(await c.Service.ApplyAsync([basis], [c.Account])).AssociatedAccountIds);
    }

    [Fact]
    public async Task SuccessfulProfileRemovalFinishesCredentialCleanupDespiteRequestCancellation()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        using var cancellation = new CancellationTokenSource();
        Assert.True(await c.Service.RemoveProfileAsync(c.Account.Id, () =>
        {
            cancellation.Cancel();
            return Task.FromResult(true);
        }, cancellation.Token));
        Assert.Null(await c.Store.ReadAsync(c.Account.Id));
    }

    private static async Task<(JsonStorageService Storage, LibraryStore Store, LibrarySyncService Service, FixtureLibraryClient Client, Account Account)> Create(TemporaryDirectory directory, IDataProtectionProvider? protection = null)
    {
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var account = new Account("steam_a", "Alice", Platform.Steam, "synthetic-a", false);
        await storage.SaveAsync(new AppState { Accounts = [account], LibraryOwnershipVersion = GameScannerService.CurrentLibraryOwnershipVersion, LastScan = DateTime.UtcNow });
        var store = new LibraryStore(protection ?? new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        var client = new FixtureLibraryClient();
        client.Libraries[account.PlatformUserId] = [new("100", "Synthetic game")];
        return (storage, store, new(storage, store, [client]), client, account);
    }

    [Fact]
    public async Task FailedPublicationPreservesPublishedGenerationAndRecoveryBoundsAbandonedFiles()
    {
        using var directory = new TemporaryDirectory();
        var protection = new PublicationFailureProtection();
        var c = await Create(directory, protection);
        var previous = await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var published = Assert.Single(Directory.GetFiles(Path.Combine(directory.RootPath, "protected"), "*.protected"));
        protection.FailPublication = true;
        for (var i = 0; i < 3; i++)
        {
            var error = await Assert.ThrowsAsync<System.Security.Cryptography.CryptographicException>(() => c.Service.LinkAsync(c.Account.Id, "unpublished-synthetic-key"));
            Assert.IsType<IOException>(error.InnerException);
            Assert.Equal(previous, Assert.Single(await c.Service.GetStatusesAsync()));
            Assert.Equal("old-synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
            Assert.Equal(2, Directory.GetFiles(Path.Combine(directory.RootPath, "protected"), "*.protected").Length);
        }
        c.Client.Fail = true;
        var restarted = new LibrarySyncService(c.Storage, c.Store, [c.Client]);
        await Assert.ThrowsAsync<LibrarySyncException>(() => restarted.SyncAsync(c.Account.Id));
        Assert.Equal(published, Assert.Single(Directory.GetFiles(Path.Combine(directory.RootPath, "protected"), "*.protected")));
        Assert.Equal(previous, Assert.Single(await restarted.GetStatusesAsync()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task LockedSnapshotDoesNotFailCommittedRevocation(bool removeProfile)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        var root = Path.Combine(directory.RootPath, "protected");
        var published = Assert.Single(Directory.GetFiles(root, "*.protected"));
        using (File.Open(published, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            if (removeProfile) Assert.True(await c.Service.RemoveProfileAsync(c.Account.Id, () => Task.FromResult(true)));
            else await c.Service.UnlinkAsync(c.Account.Id);
            Assert.Null((await c.Store.ReadBindingAsync(c.Account.Id)).LinkId);
            Assert.False(Assert.Single(await c.Service.GetStatusesAsync()).IsLinked);
            Assert.Null(await c.Store.ReadAsync(c.Account.Id));
            Assert.Empty(await c.Service.ApplyAsync([], [c.Account]));
        }
        await c.Service.UnlinkAsync(c.Account.Id);
        Assert.Empty(Directory.GetFiles(root, "*.protected"));
    }

    [Fact]
    public async Task LockedObsoleteGenerationDoesNotFailCommittedSyncAndIsRetriedLater()
    {
        if (!OperatingSystem.IsWindows()) return;
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        var root = Path.Combine(directory.RootPath, "protected");
        var published = Assert.Single(Directory.GetFiles(root, "*.protected"));
        await c.Store.SaveAsync(c.Account.Id, new(Platform.Steam, c.Account.PlatformUserId, "orphan-synthetic-key"),
            new(c.Account.Id, Platform.Steam, c.Account.PlatformUserId, DateTimeOffset.UtcNow, [], Guid.NewGuid().ToString("N")));
        var obsolete = Directory.GetFiles(root, "*.protected").Single(path => path != published);
        using (File.Open(obsolete, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True((await c.Service.SyncAsync(c.Account.Id)).IsLinked);
            Assert.Equal("synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
            Assert.True(File.Exists(obsolete));
        }
        await c.Service.SyncAsync(c.Account.Id);
        Assert.False(File.Exists(obsolete));
        Assert.Single(Directory.GetFiles(root, "*.protected"));
    }

    [Fact]
    public async Task PruningPreservesOtherProfilesPublishedLibraryAndScopedStaging()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "alice-synthetic-key");
        var bobLink = Guid.NewGuid().ToString("N");
        await c.Store.SaveAsync("bob", new(Platform.Steam, "bob-user", "bob-synthetic-key"),
            new("bob", Platform.Steam, "bob-user", DateTimeOffset.UtcNow, [], bobLink));
        await c.Store.WriteBindingAsync("bob", new(true, bobLink));
        var root = Path.Combine(directory.RootPath, "protected");
        var bobFile = Directory.GetFiles(root, "*." + bobLink + ".protected").Single();
        var bobCiphertext = await File.ReadAllBytesAsync(bobFile);
        var bobKey = Path.GetFileName(bobFile).Split('.')[0];
        var bobTemporary = Path.Combine(root, bobKey + "." + Guid.NewGuid().ToString("N") + ".tmp");
        await File.WriteAllTextAsync(bobTemporary, "synthetic-bob-staging");
        await c.Service.SyncAsync(c.Account.Id);
        Assert.Equal(bobCiphertext, await File.ReadAllBytesAsync(bobFile));
        Assert.Equal("synthetic-bob-staging", await File.ReadAllTextAsync(bobTemporary));
        Assert.Equal("bob-synthetic-key", (await c.Store.ReadAsync("bob"))!.Credential.AccessToken);
        Assert.Equal(2, Directory.GetFiles(root, "*.protected").Length);
    }

    private sealed class PublicationFailureProtection : IDataProtectionProvider
    {
        private readonly IDataProtectionProvider inner = new EphemeralDataProtectionProvider();
        public bool FailPublication { get; set; }
        public Action? AfterBindingRead { get; set; }
        public Action? AfterSnapshotRead { get; set; }
        public IDataProtector CreateProtector(string purpose) => new Protector(this, inner.CreateProtector(purpose), purpose == "provenance");

        private sealed class Protector(PublicationFailureProtection owner, IDataProtector inner, bool binding) : IDataProtector
        {
            public IDataProtector CreateProtector(string purpose) => new Protector(owner, inner.CreateProtector(purpose), binding || purpose == "provenance");
            public byte[] Protect(byte[] plaintext)
            {
                if (binding && owner.FailPublication) throw new IOException("Synthetic publication failure");
                return inner.Protect(plaintext);
            }
            public byte[] Unprotect(byte[] protectedData)
            {
                var result = inner.Unprotect(protectedData);
                if (binding) owner.AfterBindingRead?.Invoke();
                else owner.AfterSnapshotRead?.Invoke();
                return result;
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReplacementAuthorizationRetainsPublishedLibraryUntilCompleteFetchSucceeds(bool succeeds)
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        var previous = await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var binding = await c.Store.ReadBindingAsync(c.Account.Id);
        c.Client.Libraries[c.Account.PlatformUserId] = [new("200", "Replacement title"), new("300", "Another title")];
        c.Client.BeforeFetchAsync = async () =>
        {
            Assert.Equal(previous, Assert.Single(await c.Service.GetStatusesAsync()));
            Assert.Equal("old-synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
        };
        c.Client.Fail = !succeeds;
        if (succeeds)
        {
            var updated = await c.Service.LinkAsync(c.Account.Id, "replacement-synthetic-key");
            Assert.Equal(2, updated.GameCount);
            Assert.Equal("replacement-synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
            Assert.NotEqual(binding, await c.Store.ReadBindingAsync(c.Account.Id));
        }
        else
        {
            await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.LinkAsync(c.Account.Id, "replacement-synthetic-key"));
            Assert.Equal(previous, Assert.Single(await c.Service.GetStatusesAsync()));
            Assert.Equal(binding, await c.Store.ReadBindingAsync(c.Account.Id));
            Assert.Equal("old-synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
            Assert.Equal("100", Assert.Single(await c.Service.ApplyAsync([], [c.Account])).PlatformGameId);
        }
    }

    [Fact]
    public async Task FailedSyncPreservesLastGoodSnapshotAndCredential()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        var status = await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        c.Client.Fail = true;
        await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.SyncAsync(c.Account.Id));
        Assert.Equal(status, Assert.Single(await c.Service.GetStatusesAsync()));
        Assert.Equal("synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
    }

    [Fact]
    public async Task UnlinkRemovesSyncedGamesWithoutTouchingProfilesOrVendorSessions()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        await c.Service.UnlinkAsync(c.Account.Id);
        Assert.Null(await c.Store.ReadAsync(c.Account.Id));
        Assert.Empty(await c.Service.ApplyAsync([], [c.Account]));
        Assert.Single((await c.Storage.LoadAsync()).Accounts);
    }

    [Theory]
    [InlineData("status")]
    [InlineData("overlay")]
    [InlineData("sync")]
    [InlineData("replacement-failure")]
    [InlineData("link-info")]
    [InlineData("unsupported-platform")]
    public async Task ObservedIdentityChangeCannotBeUndoneByStaleStateReplay(string observation)
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var statePath = Path.Combine(directory.RootPath, "state", "state.json");
        var staleState = await File.ReadAllBytesAsync(statePath);
        var changed = c.Account with
        {
            PlatformUserId = "synthetic-replacement-user",
            Platform = observation == "unsupported-platform" ? Platform.Riot : Platform.Steam
        };
        var state = await c.Storage.LoadAsync();
        state.Accounts = [changed];
        await c.Storage.SaveAsync(state);
        switch (observation)
        {
            case "link-info":
                await c.Service.GetLinkInfoAsync(c.Account.Id);
                break;
            case "overlay":
                Assert.Empty(await c.Service.ApplyAsync([], [changed]));
                break;
            case "sync":
                await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.SyncAsync(c.Account.Id));
                break;
            case "replacement-failure":
                c.Client.Fail = true;
                await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.LinkAsync(c.Account.Id, "failed-replacement-key"));
                break;
            default:
                Assert.DoesNotContain(await c.Service.GetStatusesAsync(), status => status.IsLinked);
                break;
        }
        Assert.Null((await c.Store.ReadBindingAsync(c.Account.Id)).LinkId);
        await File.WriteAllBytesAsync(statePath, staleState);
        var restarted = new LibrarySyncService(c.Storage, c.Store, [c.Client]);
        Assert.False(Assert.Single(await restarted.GetStatusesAsync()).IsLinked);
        await Assert.ThrowsAsync<LibrarySyncException>(() => restarted.SyncAsync(c.Account.Id));
        var weakCache = new Game("steam_100", "Old cached title", Platform.Steam, "", null, null, null, [c.Account.Id]) { PlatformGameId = "100" };
        Assert.Empty(Assert.Single(await restarted.ApplyAsync([weakCache], [c.Account])).AssociatedAccountIds);
    }

    [Fact]
    public async Task IdentityChangeDuringFailedFetchCannotBeRestoredByStaleStateReplay()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var statePath = Path.Combine(directory.RootPath, "state", "state.json");
        var staleState = await File.ReadAllBytesAsync(statePath);
        c.Client.BeforeFetchAsync = async () =>
        {
            var state = await c.Storage.LoadAsync();
            state.Accounts = [c.Account with { PlatformUserId = "different-user" }];
            await c.Storage.SaveAsync(state);
        };
        c.Client.Fail = true;
        await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.SyncAsync(c.Account.Id));
        await File.WriteAllBytesAsync(statePath, staleState);
        var restarted = new LibrarySyncService(c.Storage, c.Store, [c.Client]);
        Assert.False(Assert.Single(await restarted.GetStatusesAsync()).IsLinked);
        Assert.Null(await c.Store.ReadAsync(c.Account.Id));
    }

    [Theory]
    [InlineData("link")]
    [InlineData("cancel")]
    [InlineData("profile-removed")]
    public async Task FailedPlatformFlowsReconcileIdentityBeforePropagatingFailure(string flow)
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var statePath = Path.Combine(directory.RootPath, "state", "state.json");
        var staleState = await File.ReadAllBytesAsync(statePath);
        using var cancellation = new CancellationTokenSource();
        async Task Fail()
        {
            var state = await c.Storage.LoadAsync();
            state.Accounts = flow == "profile-removed" ? [] : [c.Account with { PlatformUserId = "different-user" }];
            await c.Storage.SaveAsync(state);
            if (flow == "cancel")
            {
                cancellation.Cancel();
                throw new OperationCanceledException(cancellation.Token);
            }
            throw new LibrarySyncException("Synthetic platform failure");
        }
        if (flow == "link") c.Client.BeforeLinkAsync = Fail;
        else c.Client.BeforeFetchAsync = Fail;
        if (flow == "cancel") await Assert.ThrowsAnyAsync<OperationCanceledException>(() => c.Service.SyncAsync(c.Account.Id, cancellation.Token));
        else await Assert.ThrowsAsync<LibrarySyncException>(() => flow == "link"
            ? c.Service.LinkAsync(c.Account.Id, "failed-synthetic-key") : c.Service.SyncAsync(c.Account.Id));
        await File.WriteAllBytesAsync(statePath, staleState);
        var restarted = new LibrarySyncService(c.Storage, c.Store, [c.Client]);
        Assert.False(Assert.Single(await restarted.GetStatusesAsync()).IsLinked);
        Assert.Null(await c.Store.ReadAsync(c.Account.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task StatusOverlappingPublishedReplacementRetriesMixedRead(bool pauseBinding)
    {
        using var directory = new TemporaryDirectory();
        var protection = new PublicationFailureProtection();
        var c = await Create(directory, protection);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        c.Client.Libraries[c.Account.PlatformUserId] = [new("200", "Replacement title"), new("300", "Another title")];
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Pause()
        {
            protection.AfterBindingRead = null;
            protection.AfterSnapshotRead = null;
            paused.TrySetResult();
            release.Task.GetAwaiter().GetResult();
        }
        if (pauseBinding) protection.AfterBindingRead = Pause;
        else protection.AfterSnapshotRead = Pause;
        var reading = Task.Run(() => c.Service.GetStatusesAsync());
        LibraryStatus updated;
        try
        {
            await paused.Task.WaitAsync(TimeSpan.FromSeconds(5));
            updated = await c.Service.SyncAsync(c.Account.Id).WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); }
        Assert.Equal(updated, Assert.Single(await reading.WaitAsync(TimeSpan.FromSeconds(5))));
    }

    [Fact]
    public async Task ProjectionOverlappingCommittedUnlinkCannotReturnRevokedOwnership()
    {
        using var directory = new TemporaryDirectory();
        var protection = new PublicationFailureProtection();
        var c = await Create(directory, protection);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        var decrypted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        protection.AfterSnapshotRead = () =>
        {
            protection.AfterSnapshotRead = null;
            decrypted.TrySetResult();
            release.Task.GetAwaiter().GetResult();
        };
        var projection = Task.Run(() => c.Service.ApplyAsync([], [c.Account]));
        try
        {
            await decrypted.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await c.Service.UnlinkAsync(c.Account.Id).WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { release.TrySetResult(); }
        Assert.Empty(await projection.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Null(await c.Store.ReadAsync(c.Account.Id));
    }

    [Fact]
    public async Task StaleOverlayAccountCannotRevokeANewlyAuthorizedIdentity()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var replacement = c.Account with { PlatformUserId = "replacement-user" };
        var state = await c.Storage.LoadAsync();
        state.Accounts = [replacement];
        await c.Storage.SaveAsync(state);
        c.Client.Libraries[replacement.PlatformUserId] = [new("200", "New identity title")];
        await c.Service.LinkAsync(c.Account.Id, "new-synthetic-key");
        var binding = await c.Store.ReadBindingAsync(c.Account.Id);
        Assert.Empty(await c.Service.ApplyAsync([], [c.Account]));
        Assert.Equal(binding, await c.Store.ReadBindingAsync(c.Account.Id));
        Assert.True(Assert.Single(await c.Service.GetStatusesAsync()).IsLinked);
        Assert.Equal("new-synthetic-key", (await c.Store.ReadAsync(c.Account.Id))!.Credential.AccessToken);
        Assert.Equal("200", Assert.Single(await c.Service.ApplyAsync([], [replacement])).PlatformGameId);
    }

    [Fact]
    public async Task ObservedIdentityRevocationCompletesDespiteRequestCancellation()
    {
        using var directory = new TemporaryDirectory();
        var protection = new PublicationFailureProtection();
        var c = await Create(directory, protection);
        await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var state = await c.Storage.LoadAsync();
        state.Accounts = [c.Account with { PlatformUserId = "different-user" }];
        await c.Storage.SaveAsync(state);
        using var cancellation = new CancellationTokenSource();
        protection.AfterSnapshotRead = cancellation.Cancel;
        Assert.False(Assert.Single(await c.Service.GetStatusesAsync(cancellation.Token)).IsLinked);
        Assert.Null((await c.Store.ReadBindingAsync(c.Account.Id)).LinkId);
    }

    [Fact]
    public async Task IdentityChangeObservedDuringFetchCannotBeUndoneByStaleStateReplay()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "old-synthetic-key");
        var statePath = Path.Combine(directory.RootPath, "state", "state.json");
        var staleState = await File.ReadAllBytesAsync(statePath);
        c.Client.BeforeFetchAsync = async () =>
        {
            var state = await c.Storage.LoadAsync();
            state.Accounts = [c.Account with { PlatformUserId = "synthetic-changed-user" }];
            await c.Storage.SaveAsync(state);
        };
        await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.SyncAsync(c.Account.Id));
        await File.WriteAllBytesAsync(statePath, staleState);
        Assert.False(Assert.Single(await c.Service.GetStatusesAsync()).IsLinked);
        Assert.Null(await c.Store.ReadAsync(c.Account.Id));
    }

    [Fact]
    public async Task ReusingProfileIdForDifferentIdentityNeverRevivesOldLibrary()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        var state = await c.Storage.LoadAsync();
        var replacement = c.Account with { PlatformUserId = "synthetic-b" };
        state.Accounts = [replacement];
        await c.Storage.SaveAsync(state);
        Assert.False(Assert.Single(await c.Service.GetStatusesAsync()).IsLinked);
        Assert.Empty(await c.Service.ApplyAsync([], [replacement]));
        var cached = new Game("steam_100", "Old profile title", Platform.Steam, "", null, null, null, [c.Account.Id]) { PlatformGameId = "100" };
        Assert.Empty(Assert.Single(await c.Service.ApplyAsync([cached], [replacement])).AssociatedAccountIds);
        await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.SyncAsync(replacement.Id));
    }

    [Fact]
    public async Task IdentityChangeDuringFetchPreventsPersistingNewAuthorization()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        c.Client.BeforeFetchAsync = async () =>
        {
            var state = await c.Storage.LoadAsync();
            state.Accounts = [c.Account with { PlatformUserId = "synthetic-b" }];
            await c.Storage.SaveAsync(state);
        };
        await Assert.ThrowsAsync<LibrarySyncException>(() => c.Service.LinkAsync(c.Account.Id, "synthetic-key"));
        Assert.Null(await c.Store.ReadAsync(c.Account.Id));
    }

    [Fact]
    public async Task CancellingQueuedMutationDoesNotOverlapOrCancelActiveFetch()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        c.Client.BeforeFetchAsync = () => { entered.TrySetResult(); return release.Task; };
        var first = c.Service.SyncAsync(c.Account.Id);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        using var cancellation = new CancellationTokenSource();
        var queued = c.Service.SyncAsync(c.Account.Id, cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => queued);
        Assert.Equal(2, c.Client.FetchCalls);
        release.SetResult();
        Assert.True((await first).IsLinked);
    }

    [Fact]
    public async Task CorruptLibraryStatusCanRecoverByLinkingAgain()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        await File.WriteAllTextAsync(Directory.GetFiles(Path.Combine(directory.RootPath, "protected"), "*.protected").Single(), "corrupt-synthetic-data");
        Assert.False(Assert.Single(await c.Service.GetStatusesAsync()).IsLinked);
        Assert.True((await c.Service.LinkAsync(c.Account.Id, "replacement-synthetic-key")).IsLinked);
    }

    [Fact]
    public async Task EmptyButAlreadyScannedBaseCacheUsesLinkedGamesWithoutRescanning()
    {
        using var directory = new TemporaryDirectory();
        var c = await Create(directory);
        await c.Service.LinkAsync(c.Account.Id, "synthetic-key");
        var platformScanner = new FixtureGameScanner(Platform.Steam);
        var accounts = new AccountSwapperService([new FixtureAccountSwapper(Platform.Steam, c.Account)], NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([platformScanner], accounts, c.Storage, NullLogger<GameScannerService>.Instance, c.Service);
        Assert.Single(await scanner.GetGamesAsync());
        Assert.Equal(0, platformScanner.ScanCalls);
    }
}
