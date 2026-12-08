using Microsoft.Extensions.Logging.Abstractions;
using PenguinLauncher.Models;
using PenguinLauncher.Services.AccountSwapper;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Services.LaunchManager;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.LaunchManager;

public class ProfileLaunchTests
{
    [Theory]
    [InlineData(Platform.Steam)]
    [InlineData(Platform.Epic)]
    [InlineData(Platform.EA)]
    [InlineData(Platform.Riot)]
    public async Task ExplicitCaseInsensitiveOwnerChoiceSelectsOnlyThatProfile(Platform platform)
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var alice = new Account("alice", "Alice", platform, "synthetic-a", false);
        var bob = new Account("bob", "Bob", platform, "synthetic-b", false);
        var game = new Game("title", "Synthetic title", platform, "", null, null, null, [alice.Id, bob.Id]);
        await storage.SaveAsync(new AppState
        {
            LibraryOwnershipVersion = GameScannerService.CurrentLibraryOwnershipVersion,
            Games = [game], Accounts = [alice, bob]
        });
        var swapper = new FixtureAccountSwapper(platform, alice, bob);
        var accounts = new AccountSwapperService([swapper], NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([], accounts, storage, NullLogger<GameScannerService>.Instance);
        var launcher = new LaunchManagerService(scanner, accounts, NullLogger<LaunchManagerService>.Instance);

        var result = await launcher.LaunchGameAsync(new LaunchRequest("TITLE", "BOB"));

        Assert.Equal(bob, swapper.LastSwapAccount);
        Assert.Equal(1, swapper.ActiveCalls);
        Assert.False(result.Success);
        Assert.Equal("Failed to hot-swap to account: Bob", result.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PreflightAndLaunchRebuildLegacyOwnershipBeforeChoosing(bool preflight)
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var alice = new Account("steam_alice", "Alice", Platform.Steam, "synthetic-a", true);
        var bob = new Account("steam_bob", "Bob", Platform.Steam, "synthetic-b", false);
        var oldGame = new Game("title", "Synthetic title", Platform.Steam, "", null, null, null, [alice.Id]);
        await storage.SaveAsync(new AppState { Games = [oldGame], Accounts = [alice, bob] });
        var freshGame = oldGame with { AssociatedAccountIds = [alice.Id, bob.Id] };
        var platformScanner = new FixtureGameScanner(Platform.Steam, freshGame);
        var swapper = new FixtureAccountSwapper(Platform.Steam, alice, bob);
        var accounts = new AccountSwapperService([swapper], NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([platformScanner], accounts, storage, NullLogger<GameScannerService>.Instance);
        var launcher = new LaunchManagerService(scanner, accounts, NullLogger<LaunchManagerService>.Instance);

        if (preflight)
            Assert.NotNull(await launcher.CheckForConflictAsync(oldGame.Id));
        else
            Assert.Contains("Please choose an account", (await launcher.LaunchGameAsync(new LaunchRequest(oldGame.Id, null))).Message);

        Assert.Equal(1, platformScanner.ScanCalls);
        Assert.Equal(0, swapper.ActiveCalls);
        Assert.Null(swapper.LastSwapAccount);
    }

    [Fact]
    public async Task DuplicateCaseVariantsDoNotCreateAnAccountConflict()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var owner = new Account("steam_owner", "Owner", Platform.Steam, "synthetic-owner", false);
        var duplicate = owner with { Id = "STEAM_OWNER" };
        var game = new Game("title", "Synthetic title", Platform.Steam, "", null, null, null,
            [owner.Id, duplicate.Id]);
        await storage.SaveAsync(new AppState { LibraryOwnershipVersion = GameScannerService.CurrentLibraryOwnershipVersion, Games = [game], Accounts = [owner, duplicate] });
        var swapper = new FixtureAccountSwapper(Platform.Steam, owner, duplicate);
        var accounts = new AccountSwapperService([swapper], NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([], accounts, storage, NullLogger<GameScannerService>.Instance);
        var launcher = new LaunchManagerService(scanner, accounts, NullLogger<LaunchManagerService>.Instance);

        Assert.Null(await launcher.CheckForConflictAsync(game.Id));
        Assert.Equal(0, swapper.ActiveCalls);
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("epic_other")]
    [InlineData("steam_nonowner")]
    public async Task InvalidTargetDoesNotTouchAnyPlatformSession(string accountId)
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var owner = new Account("steam_owner", "Owner", Platform.Steam, "synthetic-owner", false);
        var nonOwner = new Account("steam_nonowner", "Other Steam", Platform.Steam, "synthetic-other", false);
        var epic = new Account("epic_other", "Other Epic", Platform.Epic, "synthetic-epic", false);
        var game = new Game("title", "Synthetic title", Platform.Steam, "", null, null, null, [owner.Id]);
        await storage.SaveAsync(new AppState { LibraryOwnershipVersion = GameScannerService.CurrentLibraryOwnershipVersion, Games = [game], Accounts = [owner, nonOwner, epic] });
        var swapper = new FixtureAccountSwapper(Platform.Steam, owner, nonOwner, epic);
        var accounts = new AccountSwapperService([swapper], NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([], accounts, storage, NullLogger<GameScannerService>.Instance);
        var launcher = new LaunchManagerService(scanner, accounts, NullLogger<LaunchManagerService>.Instance);

        var result = await launcher.LaunchGameAsync(new LaunchRequest(game.Id, accountId));

        Assert.False(result.Success);
        Assert.Equal("Selected account is not associated with this game.", result.Message);
        Assert.Equal(0, swapper.ActiveCalls);
        Assert.Null(swapper.LastSwapAccount);
    }

    [Fact]
    public async Task LaunchRequiresAChoiceBeforeTouchingASharedTitleSession()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var alice = new Account("steam_alice", "Alice", Platform.Steam, "synthetic-a", true);
        var bob = new Account("steam_bob", "Bob", Platform.Steam, "synthetic-b", false);
        var game = new Game("title", "Synthetic title", Platform.Steam, "", null, null, null, [alice.Id, bob.Id]);
        await storage.SaveAsync(new AppState
        {
            Games = [game], Accounts = [alice, bob], GameAccountMappings = { [game.Id] = alice.Id },
            LibraryOwnershipVersion = GameScannerService.CurrentLibraryOwnershipVersion
        });
        var swapper = new FixtureAccountSwapper(Platform.Steam, alice, bob);
        var accounts = new AccountSwapperService([swapper], NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([], accounts, storage, NullLogger<GameScannerService>.Instance);
        var launcher = new LaunchManagerService(scanner, accounts, NullLogger<LaunchManagerService>.Instance);

        var result = await launcher.LaunchGameAsync(new LaunchRequest(game.Id, null));

        Assert.False(result.Success);
        Assert.Contains("Please choose an account", result.Message);
        Assert.Equal(0, swapper.ActiveCalls);
        Assert.Null(swapper.LastSwapAccount);
    }

    [Fact]
    public async Task SavedDefaultDoesNotHideTheSharedTitleChoice()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        var alice = new Account("steam_alice", "Alice", Platform.Steam, "synthetic-a", true);
        var bob = new Account("steam_bob", "Bob", Platform.Steam, "synthetic-b", false);
        var game = new Game("title", "Synthetic title", Platform.Steam, "", null, null, null, [alice.Id, bob.Id]);
        await storage.SaveAsync(new AppState
        {
            Games = [game], Accounts = [alice, bob], GameAccountMappings = { [game.Id] = alice.Id },
            LibraryOwnershipVersion = GameScannerService.CurrentLibraryOwnershipVersion
        });
        var swapper = new FixtureAccountSwapper(Platform.Steam, alice, bob);
        var accounts = new AccountSwapperService([swapper], NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([], accounts, storage, NullLogger<GameScannerService>.Instance);
        var launcher = new LaunchManagerService(scanner, accounts, NullLogger<LaunchManagerService>.Instance);

        var conflict = await launcher.CheckForConflictAsync(game.Id);

        Assert.NotNull(conflict);
        Assert.Equal([alice.Id, bob.Id], conflict.AvailableAccounts.Select(a => a.Id));
        Assert.Equal(0, swapper.ActiveCalls);
        Assert.Null(swapper.LastSwapAccount);
    }
}
