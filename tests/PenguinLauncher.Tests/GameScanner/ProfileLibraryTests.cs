using Microsoft.Extensions.Logging.Abstractions;
using PenguinLauncher.Models;
using PenguinLauncher.Services.AccountSwapper;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.GameScanner;

public class ProfileLibraryTests
{
    [Fact]
    public async Task CurrentOwnershipCacheIsReusedUntilAnExplicitRescan()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var owner = new Account("steam_owner", "Owner", Platform.Steam, "synthetic-owner", true);
        var game = new Game("title", "Synthetic title", Platform.Steam, "", null, null, null, [owner.Id]);
        var platformScanner = new FixtureGameScanner(Platform.Steam, game);
        var accounts = new AccountSwapperService([new FixtureAccountSwapper(Platform.Steam, owner)],
            NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([platformScanner], accounts, storage, NullLogger<GameScannerService>.Instance);

        await scanner.ScanAllAsync();
        Assert.Equal(GameScannerService.CurrentLibraryOwnershipVersion, (await storage.LoadAsync()).LibraryOwnershipVersion);
        await scanner.GetGamesAsync();
        await scanner.GetGamesAsync();
        Assert.Equal(1, platformScanner.ScanCalls);
        await scanner.GetGamesAsync(forceRescan: true);
        Assert.Equal(2, platformScanner.ScanCalls);
    }

    [Theory]
    [InlineData(Platform.Steam)]
    [InlineData(Platform.Epic)]
    [InlineData(Platform.EA)]
    [InlineData(Platform.Riot)]
    public async Task SeparateAndSharedGamesKeepExactlyTheirDetectedProfiles(Platform platform)
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var alice = new Account("alice", "Alice", platform, "synthetic-a", false);
        var bob = new Account("bob", "Bob", platform, "synthetic-b", false);
        var a = new Game("alice-title", "Alice title", platform, "", null, null, null, [alice.Id]);
        var b = a with { Id = "bob-title", AssociatedAccountIds = [bob.Id] };
        var shared = a with { Id = "shared-title", AssociatedAccountIds = [alice.Id, bob.Id] };
        var accounts = new AccountSwapperService([new FixtureAccountSwapper(platform, alice, bob)],
            NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([new FixtureGameScanner(platform, a, b, shared)], accounts,
            storage, NullLogger<GameScannerService>.Instance);

        var games = await scanner.ScanAllAsync();

        Assert.Equal([alice.Id], games.Single(g => g.Id == a.Id).AssociatedAccountIds);
        Assert.Equal([bob.Id], games.Single(g => g.Id == b.Id).AssociatedAccountIds);
        Assert.Equal([alice.Id, bob.Id], games.Single(g => g.Id == shared.Id).AssociatedAccountIds);
    }

    [Fact]
    public async Task LegacyCachedOwnershipIsRebuiltFromAccountSpecificScanResults()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var alice = new Account("steam_alice", "Alice", Platform.Steam, "synthetic-a", true);
        var bob = new Account("steam_bob", "Bob", Platform.Steam, "synthetic-b", false);
        var oldGame = new Game("title", "Synthetic title", Platform.Steam, "", null, null, null, [alice.Id]);
        await storage.SaveAsync(new AppState { Games = [oldGame], Accounts = [alice, bob] });
        var freshGame = oldGame with { AssociatedAccountIds = [bob.Id] };
        var platformScanner = new FixtureGameScanner(Platform.Steam, freshGame);
        var accounts = new AccountSwapperService([new FixtureAccountSwapper(Platform.Steam, alice, bob)],
            NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([platformScanner], accounts, storage, NullLogger<GameScannerService>.Instance);

        var result = Assert.Single(await scanner.GetGamesAsync());

        Assert.Equal([bob.Id], result.AssociatedAccountIds);
        Assert.Equal(1, platformScanner.ScanCalls);
        Assert.Equal([bob.Id], Assert.Single((await storage.LoadAsync()).Games).AssociatedAccountIds);
    }

    [Fact]
    public async Task CrossPlatformMappingsCannotPutAGameInAnotherPlatformLibrary()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        await storage.SaveAsync(new AppState { GameAccountMappings = { ["title"] = "ea_alice" } });
        var steamAccount = new Account("steam_bob", "Bob", Platform.Steam, "synthetic-b", true);
        var eaAccount = new Account("ea_alice", "Alice", Platform.EA, "synthetic-a", false);
        var accounts = new AccountSwapperService(
            [new FixtureAccountSwapper(Platform.Steam, steamAccount), new FixtureAccountSwapper(Platform.EA, eaAccount)],
            NullLogger<AccountSwapperService>.Instance);
        var game = new Game("title", "Synthetic title", Platform.Steam, "", null, null, null, [steamAccount.Id]);
        var scanner = new GameScannerService([new FixtureGameScanner(Platform.Steam, game)], accounts,
            storage, NullLogger<GameScannerService>.Instance);

        var result = Assert.Single(await scanner.ScanAllAsync());

        Assert.Equal([steamAccount.Id], result.AssociatedAccountIds);
    }

    [Fact]
    public async Task RemovedAndWrongPlatformProfileIdsAreNotLibraryOwners()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var owner = new Account("steam_bob", "Bob", Platform.Steam, "synthetic-b", true);
        var wrongPlatform = new Account("epic_alice", "Alice", Platform.Epic, "synthetic-a", false);
        var accounts = new AccountSwapperService(
            [new FixtureAccountSwapper(Platform.Steam, owner), new FixtureAccountSwapper(Platform.Epic, wrongPlatform)],
            NullLogger<AccountSwapperService>.Instance);
        var game = new Game("title", "Synthetic title", Platform.Steam, "", null, null, null,
            ["STEAM_BOB", "steam_removed", wrongPlatform.Id, "steam_bob"]);
        var scanner = new GameScannerService([new FixtureGameScanner(Platform.Steam, game)], accounts,
            storage, NullLogger<GameScannerService>.Instance);

        var result = Assert.Single(await scanner.ScanAllAsync());

        Assert.Equal([owner.Id], result.AssociatedAccountIds);
    }

    [Theory]
    [InlineData(Platform.Steam)]
    [InlineData(Platform.Epic)]
    [InlineData(Platform.EA)]
    [InlineData(Platform.Riot)]
    public async Task UnknownOwnershipIsNotAssignedToEveryPlatformProfile(Platform platform)
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var alice = new Account("alice", "Alice", platform, "synthetic-a", true);
        var bob = new Account("bob", "Bob", platform, "synthetic-b", false);
        var game = new Game("title", "Synthetic title", platform, "", null, null, null, []);
        var swapper = new FixtureAccountSwapper(platform, alice, bob);
        var accounts = new AccountSwapperService([swapper], NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([new FixtureGameScanner(platform, game)], accounts,
            storage, NullLogger<GameScannerService>.Instance);

        var result = Assert.Single(await scanner.ScanAllAsync());

        Assert.Empty(result.AssociatedAccountIds);
        Assert.Empty(Assert.Single((await storage.LoadAsync()).Games).AssociatedAccountIds);
    }
}
