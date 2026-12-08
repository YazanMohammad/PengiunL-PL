using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using System.Text.Json;
using PenguinLauncher.Models;
using PenguinLauncher.Services.LibrarySync;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.LibrarySync;

public class LibraryTransactionTests
{
    [Theory]
    [InlineData("snapshot")]
    [InlineData("binding")]
    public async Task StagingAndPublicationRespectTheSharedStateBoundary(string pauseAt)
    {
        using var directory = new TemporaryDirectory();
        var protection = new PausingProtection();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var store = new LibraryStore(protection, Path.Combine(directory.RootPath, "protected"));
        var client = new FixtureLibraryClient();
        var service = new LibrarySyncService(storage, store, [client]);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        client.Libraries[account.PlatformUserId] = [new("100", "Synthetic game")];
        await storage.SaveAsync(new AppState { Accounts = [account] });
        await service.LinkAsync(account.Id, "synthetic-key");
        protection.PauseAt = pauseAt;
        var update = Task.Run(() => service.SyncAsync(account.Id));
        Task? save = null;
        try
        {
            await protection.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            save = storage.SaveAsync(new AppState { Accounts = [account with { PlatformUserId = "user-b" }] });
            if (pauseAt == "binding") Assert.False(save.IsCompleted);
            else
            {
                await save.WaitAsync(TimeSpan.FromSeconds(5));
                await storage.SaveAsync(new AppState { Accounts = [account] });
            }
        }
        finally { protection.Release.TrySetResult(); }
        if (pauseAt == "snapshot") await Assert.ThrowsAsync<LibrarySyncException>(() => update);
        else
        {
            Assert.True((await update.WaitAsync(TimeSpan.FromSeconds(5))).IsLinked);
            await save!.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.False(Assert.Single(await service.GetStatusesAsync()).IsLinked);
        Assert.Null(await store.ReadAsync(account.Id));
    }

    [Theory]
    [InlineData("sync")]
    [InlineData("unlink")]
    [InlineData("remove")]
    public async Task LockedStateFileDoesNotFailCommittedProtectedMutation(string action)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var directory = new TemporaryDirectory();
        var protection = new PausingProtection();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var store = new LibraryStore(protection, Path.Combine(directory.RootPath, "protected"));
        var client = new FixtureLibraryClient();
        var service = new LibrarySyncService(storage, store, [client]);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        client.Libraries[account.PlatformUserId] = [];
        await storage.SaveAsync(new AppState { Accounts = [account] });
        await service.LinkAsync(account.Id, "synthetic-key");
        protection.PauseAt = "binding";
        var mutation = Task.Run(async () =>
        {
            if (action == "sync") return (await service.SyncAsync(account.Id)).IsLinked;
            if (action == "remove") return await service.RemoveProfileAsync(account.Id, () => Task.FromResult(true));
            await service.UnlinkAsync(account.Id);
            return true;
        });
        try
        {
            await protection.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var locked = File.Open(Path.Combine(directory.RootPath, "state", "state.json"), FileMode.Open, FileAccess.Read, FileShare.None);
            protection.Release.TrySetResult();
            Assert.True(await mutation.WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally { protection.Release.TrySetResult(); }
        Assert.Equal(action == "sync", Assert.Single(await service.GetStatusesAsync()).IsLinked);
    }

    [Fact]
    public async Task MissingSnapshotCannotBypassIdentityRevocationWhenCiphertextReturns()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var storeRoot = Path.Combine(directory.RootPath, "protected");
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), storeRoot);
        var client = new FixtureLibraryClient();
        var service = new LibrarySyncService(storage, store, [client]);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        client.Libraries[account.PlatformUserId] = [];
        await storage.SaveAsync(new AppState { Accounts = [account] });
        await service.LinkAsync(account.Id, "synthetic-key");
        var statePath = Path.Combine(directory.RootPath, "state", "state.json");
        var stale = await File.ReadAllBytesAsync(statePath);
        var snapshotPath = Assert.Single(Directory.GetFiles(storeRoot, "*.protected"));
        var ciphertext = await File.ReadAllBytesAsync(snapshotPath);
        File.Delete(snapshotPath);
        await storage.SaveAsync(new AppState { Accounts = [account with { PlatformUserId = "user-b" }] });
        await File.WriteAllBytesAsync(statePath, stale);
        await File.WriteAllBytesAsync(snapshotPath, ciphertext);
        Assert.False(Assert.Single(await service.GetStatusesAsync()).IsLinked);
        Assert.Null(await store.ReadAsync(account.Id));
    }

    [Fact]
    public async Task UnsupportedProtectedPersistenceDoesNotBlockOrdinaryIdentitySaves()
    {
        using var directory = new TemporaryDirectory();
        var protectedRoot = Path.Combine(directory.RootPath, "protected");
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), protectedRoot, writesEnabled: false);
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"), store);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        await storage.SaveAsync(new AppState { Accounts = [account] });
        await storage.SaveAsync(new AppState { Accounts = [account with { PlatformUserId = "user-b" }] });
        Assert.Equal("user-b", Assert.Single((await storage.LoadAsync()).Accounts).PlatformUserId);
        Assert.False(Directory.Exists(protectedRoot));
    }

    [Fact]
    public async Task ConflictingDuplicateIdentityCannotBeSavedAsACanonicalProfile()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        await Assert.ThrowsAsync<LibrarySyncException>(() => storage.SaveAsync(new AppState
        {
            Accounts = [account, account with { Id = "PROFILE", PlatformUserId = "user-b" }]
        }));
        Assert.False(File.Exists(Path.Combine(directory.RootPath, "state.json")));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InitialObservationRevokesProfilesAbsentAfterRestart(bool hasBinding)
    {
        using var directory = new TemporaryDirectory();
        var stateRoot = Path.Combine(directory.RootPath, "state");
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        var storage = new JsonStorageService(stateRoot, store);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        var original = new AppState { Accounts = [account] };
        await storage.SaveAsync(original);
        var generation = hasBinding ? Guid.NewGuid().ToString("N") : null;
        await store.SaveAsync(account.Id, new(Platform.Steam, account.PlatformUserId, "synthetic-key"),
            new(account.Id, account.Platform, account.PlatformUserId, DateTimeOffset.UtcNow, [], generation));
        if (hasBinding) await store.WriteBindingAsync(account.Id, new(true, generation));
        await File.WriteAllTextAsync(Path.Combine(stateRoot, "state.json"), "{\"accounts\":[]}");
        var restartedStorage = new JsonStorageService(stateRoot, store);
        var restarted = new LibrarySyncService(restartedStorage, store, [new FixtureLibraryClient()]);
        Assert.Empty(await restarted.GetStatusesAsync());
        await restartedStorage.SaveAsync(original);
        Assert.False(Assert.Single(await restarted.GetStatusesAsync()).IsLinked);
        Assert.Null(await store.ReadAsync(account.Id));
    }

    [Fact]
    public async Task InitialInventoryRevokesOnlyProfilesMissingFromOrdinaryState()
    {
        using var directory = new TemporaryDirectory();
        var stateRoot = Path.Combine(directory.RootPath, "state");
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        var storage = new JsonStorageService(stateRoot, store);
        var alice = new Account("alice", "Alice", Platform.Steam, "user-a", false);
        var bob = alice with { Id = "bob", PlatformUserId = "user-b" };
        await storage.SaveAsync(new AppState { Accounts = [alice, bob] });
        foreach (var account in new[] { alice, bob })
        {
            var generation = Guid.NewGuid().ToString("N");
            await store.SaveAsync(account.Id, new(Platform.Steam, account.PlatformUserId, "synthetic-key"),
                new(account.Id, account.Platform, account.PlatformUserId, DateTimeOffset.UtcNow, [], generation));
            await store.WriteBindingAsync(account.Id, new(true, generation));
        }
        var retainedBinding = await store.ReadBindingAsync(bob.Id);
        await File.WriteAllTextAsync(Path.Combine(stateRoot, "state.json"), JsonSerializer.Serialize(
            new AppState { Accounts = [bob] }, new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
        var restarted = new LibrarySyncService(new JsonStorageService(stateRoot, store), store, [new FixtureLibraryClient()]);
        Assert.True(Assert.Single(await restarted.GetStatusesAsync()).IsLinked);
        Assert.Equal(retainedBinding, await store.ReadBindingAsync(bob.Id));
        Assert.Null(await store.ReadAsync(alice.Id));
        Assert.NotNull(await store.ReadAsync(bob.Id));
    }

    [Fact]
    public async Task AttachingStoreReconcilesIdentityPreviouslyLoadedWithoutProtection()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        var original = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        var replacement = original with { PlatformUserId = "user-b" };
        await storage.SaveAsync(new AppState { Accounts = [replacement] });
        await store.SaveAsync(original.Id, new(Platform.Steam, original.PlatformUserId, "synthetic-key"),
            new(original.Id, original.Platform, original.PlatformUserId, DateTimeOffset.UtcNow, []));
        var service = new LibrarySyncService(storage, store, [new FixtureLibraryClient()]);
        await storage.SaveAsync(new AppState { Accounts = [replacement] });
        await storage.SaveAsync(new AppState { Accounts = [original] });
        Assert.False(Assert.Single(await service.GetStatusesAsync()).IsLinked);
    }

    [Fact]
    public void ProductionStorageConstructorIsBoundBeforeCoordinatorResolution()
    {
        using var directory = new TemporaryDirectory();
        var services = new ServiceCollection();
        services.AddSingleton(new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected")));
        services.AddSingleton<JsonStorageService>();
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true });
        // Construction performs no I/O; never load/save this default-path storage.
        var storage = provider.GetRequiredService<JsonStorageService>();
        var other = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "other"));
        Assert.Throws<InvalidOperationException>(() => new LibrarySyncService(storage, other, []));
    }

    [Fact]
    public async Task InjectedStorageRevokesIdentityWithoutResolvingTheCoordinator()
    {
        using var directory = new TemporaryDirectory();
        var services = new ServiceCollection();
        services.AddSingleton(new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected")));
        services.AddSingleton(provider => ActivatorUtilities.CreateInstance<JsonStorageService>(provider, Path.Combine(directory.RootPath, "state")));
        await using var provider = services.BuildServiceProvider();
        var storage = provider.GetRequiredService<JsonStorageService>();
        var store = provider.GetRequiredService<LibraryStore>();
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        await storage.SaveAsync(new AppState { Accounts = [account] });
        var link = Guid.NewGuid().ToString("N");
        await store.SaveAsync(account.Id, new(Platform.Steam, account.PlatformUserId, "synthetic-key"),
            new(account.Id, account.Platform, account.PlatformUserId, DateTimeOffset.UtcNow, [], link));
        await store.WriteBindingAsync(account.Id, new(true, link));
        await storage.SaveAsync(new AppState { Accounts = [account with { PlatformUserId = "user-b" }] });
        await storage.SaveAsync(new AppState { Accounts = [account] });
        Assert.Null(await store.ReadAsync(account.Id));
    }

    [Fact]
    public async Task FailedRemovalRestoresBindingWhenIdentityNeverChanged()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        var client = new FixtureLibraryClient();
        var service = new LibrarySyncService(storage, store, [client]);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        client.Libraries[account.PlatformUserId] = [];
        await storage.SaveAsync(new AppState { Accounts = [account] });
        var previous = await service.LinkAsync(account.Id, "synthetic-key");
        Assert.False(await service.RemoveProfileAsync(account.Id, () => Task.FromResult(false)));
        Assert.Equal(previous, Assert.Single(await service.GetStatusesAsync()));
    }

    private sealed class PausingProtection : IDataProtectionProvider
    {
        private readonly IDataProtectionProvider inner = new EphemeralDataProtectionProvider();
        public string? PauseAt { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IDataProtector CreateProtector(string purpose) => new Protector(this, inner.CreateProtector(purpose), purpose == "provenance");

        private sealed class Protector(PausingProtection owner, IDataProtector inner, bool binding) : IDataProtector
        {
            public IDataProtector CreateProtector(string purpose) => new Protector(owner, inner.CreateProtector(purpose), binding || purpose == "provenance");
            public byte[] Protect(byte[] plaintext)
            {
                var result = inner.Protect(plaintext);
                if (owner.PauseAt == (binding ? "binding" : "snapshot"))
                {
                    owner.PauseAt = null;
                    owner.Entered.TrySetResult();
                    owner.Release.Task.GetAwaiter().GetResult();
                }
                return result;
            }
            public byte[] Unprotect(byte[] protectedData) => inner.Unprotect(protectedData);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IdentityRoundTripDuringFetchRejectsInFlightPublication(bool initiallyLinked)
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        var client = new FixtureLibraryClient();
        var service = new LibrarySyncService(storage, store, [client]);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        client.Libraries[account.PlatformUserId] = [new("100", "Synthetic game")];
        await storage.SaveAsync(new AppState { Accounts = [account] });
        if (initiallyLinked) await service.LinkAsync(account.Id, "synthetic-key");
        client.BeforeFetchAsync = async () =>
        {
            await storage.SaveAsync(new AppState { Accounts = [account with { PlatformUserId = "user-b" }] });
            await storage.SaveAsync(new AppState { Accounts = [account] });
        };
        await Assert.ThrowsAsync<LibrarySyncException>(() => initiallyLinked
            ? service.SyncAsync(account.Id) : service.LinkAsync(account.Id, "synthetic-key"));
        Assert.False(Assert.Single(await service.GetStatusesAsync()).IsLinked);
        Assert.Null(await store.ReadAsync(account.Id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FailedRemovalCannotRestoreABindingAcrossIdentityRoundTrip(bool throws)
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        var client = new FixtureLibraryClient();
        var service = new LibrarySyncService(storage, store, [client]);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        client.Libraries[account.PlatformUserId] = [new("100", "Synthetic game")];
        await storage.SaveAsync(new AppState { Accounts = [account] });
        await service.LinkAsync(account.Id, "synthetic-key");
        async Task<bool> Remove()
        {
            await storage.SaveAsync(new AppState { Accounts = [account with { PlatformUserId = "user-b" }] });
            await storage.SaveAsync(new AppState { Accounts = [account] });
            if (throws) throw new LibrarySyncException("Synthetic removal failure");
            return false;
        }
        if (throws) await Assert.ThrowsAsync<LibrarySyncException>(() => service.RemoveProfileAsync(account.Id, Remove));
        else Assert.False(await service.RemoveProfileAsync(account.Id, Remove));
        Assert.False(Assert.Single(await service.GetStatusesAsync()).IsLinked);
        Assert.Null(await store.ReadAsync(account.Id));
    }

    [Fact]
    public async Task IdentityChangingSaveRevokesAuthorizationBeforeUnobservedStaleStateReplay()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        var client = new FixtureLibraryClient();
        var service = new LibrarySyncService(storage, store, [client]);
        var account = new Account("profile", "Alice", Platform.Steam, "user-a", false);
        client.Libraries[account.PlatformUserId] = [new("100", "Synthetic game")];
        await storage.SaveAsync(new AppState { Accounts = [account] });
        await service.LinkAsync(account.Id, "synthetic-key");
        var path = Path.Combine(directory.RootPath, "state", "state.json");
        var stale = await File.ReadAllBytesAsync(path);
        var state = await storage.LoadAsync();
        state.Accounts = [account with { PlatformUserId = "user-b" }];
        await storage.SaveAsync(state);
        await File.WriteAllBytesAsync(path, stale);
        Assert.False(Assert.Single(await service.GetStatusesAsync()).IsLinked);
        Assert.Null(await store.ReadAsync(account.Id));
    }
}
