using Microsoft.AspNetCore.DataProtection;
using PenguinLauncher.Models;
using PenguinLauncher.Services.LibrarySync;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.LibrarySync;

public sealed class FixtureLibraryClient : IPlatformLibraryClient
{
    public Platform Platform => Platform.Steam;
    public bool Fail { get; set; }
    public Func<Task>? BeforeFetchAsync { get; set; }
    public Func<Task>? BeforeLinkAsync { get; set; }
    public int FetchCalls { get; private set; }
    public Dictionary<string, LibraryEntry[]> Libraries { get; } = [];
    public LibraryLinkInfo GetLinkInfo() => new("https://steamcommunity.com/dev/apikey", "Synthetic key", "Synthetic instructions");
    public async Task<LibraryCredential> LinkAsync(string user, string key, CancellationToken cancellationToken = default)
    {
        if (BeforeLinkAsync is not null) await BeforeLinkAsync();
        return new LibraryCredential(Platform, user, key);
    }
    public async Task<(LibraryCredential Credential, IReadOnlyList<LibraryEntry> Games)> FetchLibraryAsync(LibraryCredential credential, CancellationToken cancellationToken = default)
    {
        FetchCalls++;
        if (BeforeFetchAsync is not null) await BeforeFetchAsync();
        if (Fail) throw new LibrarySyncException("Synthetic failure");
        return (credential, (IReadOnlyList<LibraryEntry>)Libraries[credential.PlatformUserId]);
    }
}

public class LibrarySyncServiceTests
{
    [Fact]
    public async Task LinkingTwoProfilesMergesInstalledAndSharedTitlesWithoutCrossAccountLeakage()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        var alice = new Account("steam_a", "Alice", Platform.Steam, "synthetic-a", false);
        var bob = alice with { Id = "steam_b", DisplayName = "Bob", PlatformUserId = "synthetic-b" };
        await storage.SaveAsync(new AppState { Accounts = [alice, bob] });
        var client = new FixtureLibraryClient();
        client.Libraries[alice.PlatformUserId] = [new("100", "Alice game"), new("300", "Shared")];
        client.Libraries[bob.PlatformUserId] = [new("200", "Bob game"), new("300", "Shared")];
        var service = new LibrarySyncService(storage, store, [client]);
        await service.LinkAsync(alice.Id, "synthetic-key", CancellationToken.None);
        await service.LinkAsync(bob.Id, "synthetic-key", CancellationToken.None);
        List<Game> basis = [new("steam_100", "Installed", Platform.Steam, "synthetic-path", null, null, null, [alice.Id, bob.Id]) { PlatformGameId = "100" }];
        List<Game> result = await service.ApplyAsync(basis, new List<Account> { alice, bob }, CancellationToken.None);
        Assert.Equal([alice.Id], result.Single(game => game.PlatformGameId == "100").AssociatedAccountIds);
        Assert.True(result.Single(game => game.PlatformGameId == "100").IsInstalled);
        Assert.Equal([bob.Id], result.Single(game => game.PlatformGameId == "200").AssociatedAccountIds);
        Assert.False(result.Single(game => game.PlatformGameId == "200").IsInstalled);
        Assert.Equal([alice.Id, bob.Id], result.Single(game => game.PlatformGameId == "300").AssociatedAccountIds);
    }
}
