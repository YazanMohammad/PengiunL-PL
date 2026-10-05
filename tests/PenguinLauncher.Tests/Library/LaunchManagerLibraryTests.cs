using System.Collections.Immutable;
using Microsoft.Extensions.Logging.Abstractions;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Services.LaunchManager;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public sealed class LaunchManagerLibraryTests
{
    private static readonly Account Owner = new("a", "Synthetic", Platform.Epic, "subject", false);
    private static readonly Game Installed = new("game", "Synthetic title", Platform.Epic, "synthetic-path", "synthetic://launch", null, null, ["a"]);

    [Fact]
    public async Task ExistingEffectsOrderIsPreserved()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed, [Owner]);
        var result = await fixture.Manager.LaunchGameAsync(new("game", "a"));

        Assert.True(result.Success);
        Assert.True(result.AccountSwapped);
        Assert.Equal(["active:Epic", "swap:Epic:a", "delay", "launch:game"], fixture.Effects.Calls);
    }

    [Fact]
    public async Task MappedAccountIsNotAnOwner()
    {
        var unknown = Installed with { AssociatedAccountIds = ["a", "b"] };
        await using var preferred = await LaunchFixture.CreateAsync(unknown, [Owner, Other], "a");
        var result = await preferred.Manager.LaunchGameAsync(new("game", null));
        Assert.True(result.Success);
        Assert.Contains("swap:Epic:a", preferred.Effects.Calls);
        await using var unmapped = await LaunchFixture.CreateAsync(unknown, [Owner, Other]);
        Assert.Null(await unmapped.Manager.CheckForConflictAsync("game"));
        Assert.Empty(unmapped.Effects.Calls);
    }

    [Fact]
    public async Task CrossPlatformExplicitTargetNeverSwaps()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed, [Owner, Other with { Platform = Platform.Steam }]);
        var result = await fixture.Manager.LaunchGameAsync(new("game", "b"));
        Assert.False(result.Success);
        Assert.Empty(fixture.Effects.Calls);
    }

    [Fact]
    public async Task DisconnectedSingleOwnerDoesNotAutoSwap()
    {
        var disconnected = Installed with { Memberships = [Member("a", false)] };
        await using var fixture = await LaunchFixture.CreateAsync(disconnected, [Owner]);
        var result = await fixture.Manager.LaunchGameAsync(new("game", null));
        Assert.True(result.Success);
        Assert.False(result.AccountSwapped);
        Assert.Equal(["launch:game"], fixture.Effects.Calls);
    }

    [Fact]
    public async Task VerifiedEntryRejectsNonMemberPreference()
    {
        var verified = Installed with { Memberships = [Member("a")] };
        await using var fixture = await LaunchFixture.CreateAsync(verified, [Owner, Other], "b");
        var result = await fixture.Manager.LaunchGameAsync(new("game", null));
        Assert.False(result.Success);
        Assert.Empty(fixture.Effects.Calls);
        Assert.DoesNotContain("does not own", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LaunchReadsProjectionNotLegacyGames()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed, [Owner], legacyGame: Installed with { Name = "Stale legacy title" });
        Assert.True((await fixture.Manager.LaunchGameAsync(new("game", null))).Success);
        Assert.Equal("Synthetic title", Assert.Single(fixture.Effects.LaunchedGames).Name);
    }

    [Fact]
    public async Task TwoConnectedOwnersPrompt()
    {
        var game = Installed with { AssociatedAccountIds = ["a", "b", "extra"], Memberships = [Member("a"), Member("b")] };
        var extra = new Account("extra", "Nonmember", Platform.Epic, "extra", false);
        await using var fixture = await LaunchFixture.CreateAsync(game, [Owner, Other, extra]);
        var conflict = await fixture.Manager.CheckForConflictAsync("game");
        Assert.NotNull(conflict);
        Assert.Equal(["a", "b"], conflict.AvailableAccounts.Select(a => a.Id));
        Assert.False((await fixture.Manager.LaunchGameAsync(new("game", null))).Success);
        Assert.Empty(fixture.Effects.Calls);
    }

    [Fact]
    public async Task DeletedAccountCannotBeTargeted()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed with { Memberships = [Member("a")] }, []);
        Assert.False((await fixture.Manager.LaunchGameAsync(new("game", "a"))).Success);
        Assert.Empty(fixture.Effects.Calls);
    }

    [Fact]
    public async Task UnknownInstallCannotInferInstall()
    {
        var game = Installed with { InstallationStatus = InstallationStatus.Unknown, CanInstall = true, Memberships = [Member("a")] };
        await using var fixture = await LaunchFixture.CreateAsync(game, [Owner]);
        Assert.False((await fixture.Manager.LaunchGameAsync(new("game", "a"))).Success);
        Assert.Empty(fixture.Effects.Calls);
    }

    [Fact]
    public async Task UninstalledWithoutValidatedActionIsUnavailable()
    {
        var game = Installed with { IsInstalled = false, Memberships = [Member("a")] };
        await using var fixture = await LaunchFixture.CreateAsync(game, [Owner]);
        Assert.False((await fixture.Manager.LaunchGameAsync(new("game", "a"))).Success);
        Assert.Empty(fixture.Effects.Calls);
    }

    [Fact]
    public async Task InstalledWithoutLaunchMetadataIsUnavailable()
    {
        var game = Installed with { InstallPath = "", LaunchUri = null, Memberships = [Member("a")] };
        await using var fixture = await LaunchFixture.CreateAsync(game, [Owner]);
        Assert.False((await fixture.Manager.LaunchGameAsync(new("game", "a"))).Success);
        Assert.Empty(fixture.Effects.Calls);
    }

    [Fact]
    public async Task InstalledCurrentSessionStillLaunches()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed, [Owner, Other]);
        var result = await fixture.Manager.LaunchGameAsync(new("game", null));
        Assert.True(result.Success);
        Assert.False(result.AccountSwapped);
        Assert.Equal(["launch:game"], fixture.Effects.Calls);
    }

    [Fact]
    public async Task ExistingKnownTargetSwapThenLaunchOrder()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed with { Memberships = [Member("a")] }, [Owner]);
        var result = await fixture.Manager.LaunchGameAsync(new("game", null));
        Assert.True(result.Success);
        Assert.True(result.AccountSwapped);
        Assert.Equal(["active:Epic", "swap:Epic:a", "delay", "launch:game"], fixture.Effects.Calls);
    }

    [Fact]
    public async Task MatchingActiveAccountSkipsSwapAndDelay()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed with { Memberships = [Member("a")] }, [Owner]);
        fixture.Effects.ActiveAccount = Owner;
        var result = await fixture.Manager.LaunchGameAsync(new("game", null));
        Assert.True(result.Success);
        Assert.False(result.AccountSwapped);
        Assert.Equal(["active:Epic", "launch:game"], fixture.Effects.Calls);
    }

    [Fact]
    public async Task FailedSwapDoesNotLaunch()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed with { Memberships = [Member("a")] }, [Owner]);
        fixture.Effects.SwapSucceeds = false;
        var result = await fixture.Manager.LaunchGameAsync(new("game", null));
        Assert.False(result.Success);
        Assert.False(result.AccountSwapped);
        Assert.Equal(["active:Epic", "swap:Epic:a"], fixture.Effects.Calls);
    }

    [Fact]
    public async Task ValidatedInstallActionRetainsProtocolLaunchRequest()
    {
        var game = Installed with { IsInstalled = false, CanInstall = true, Memberships = [Member("a")] };
        await using var fixture = await LaunchFixture.CreateAsync(game, [Owner]);
        fixture.Effects.ActiveAccount = Owner;
        Assert.True((await fixture.Manager.LaunchGameAsync(new("game", "a"))).Success);
        Assert.Equal(["active:Epic", "launch:game"], fixture.Effects.Calls);
        var launched = Assert.Single(fixture.Effects.LaunchedGames);
        Assert.True(launched.CanInstall);
        Assert.Equal("synthetic://launch", launched.LaunchUri);
    }

    [Fact]
    public async Task MissingLegacyGameStillUsesProjection()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed, [Owner], includeLegacy: false);
        Assert.True((await fixture.Manager.LaunchGameAsync(new("game", null))).Success);
        Assert.Equal(["launch:game"], fixture.Effects.Calls);
    }

    [Fact]
    public async Task RejectedLaunchRequestReportsFailure()
    {
        await using var fixture = await LaunchFixture.CreateAsync(Installed, [Owner]);
        fixture.Effects.LaunchSucceeds = false;
        Assert.False((await fixture.Manager.LaunchGameAsync(new("game", null))).Success);
        Assert.Equal(["launch:game"], fixture.Effects.Calls);
    }

    private static readonly Account Other = new("b", "Other synthetic", Platform.Epic, "subject-b", false);
    private static GameMembershipInfo Member(string id, bool auto = true) =>
        new(id, MembershipEvidence.AuthenticatedLibrary, DateTimeOffset.UnixEpoch, !auto, auto);

    private sealed class LaunchFixture : IAsyncDisposable
    {
        private readonly TemporaryDirectory directory = new();
        public RecordingLaunchEffects Effects { get; } = new();
        public LaunchManagerService Manager { get; private set; } = null!;

        public static async Task<LaunchFixture> CreateAsync(Game game, ImmutableArray<Account> accounts,
            string? preferred = null, Game? legacyGame = null, bool includeLegacy = true)
        {
            var fixture = new LaunchFixture();
            var storage = new JsonStorageService(fixture.directory.RootPath);
            await storage.SaveAsync(new AppState
            {
                Games = includeLegacy ? [legacyGame ?? game] : [],
                Accounts = [.. accounts],
                GameAccountMappings = preferred is null ? [] : new() { [game.Id] = preferred }
            });
            var key = new GameKey(game.Platform, "synthetic-product");
            var store = new ProjectedStore(LibraryDocument.Empty with
            {
                LegacyMigrationComplete = true,
                Games = [new(key, game.Id, game.Name, null, null, game.LaunchUri, game.CanInstall)],
                Installations = [new(key, game.InstallPath, game.InstallationStatus, DateTimeOffset.UnixEpoch, false)],
                Bindings = [.. game.Memberships.Select(m => new LibraryBinding("binding-" + m.AccountId, m.AccountId,
                    game.Platform, "synthetic", "subject-" + m.AccountId, 0, m.CanAutoSelect ? BindingState.Connected : BindingState.Disconnected))],
                Memberships = [.. game.Memberships.Select(m => new LibraryMembership(key, m.AccountId, "binding-" + m.AccountId,
                    "subject-" + m.AccountId, m.Evidence, m.ObservedAt, "synthetic-revision"))]
            });
            var catalog = new SyntheticAccountCatalog { Accounts = accounts };
            var scanner = new GameScannerService(null!, store, new LibraryMigration(null!, store, TimeProvider.System), new LibraryProjectionService(), catalog);
            fixture.Manager = new(scanner, catalog, storage, fixture.Effects, new LibraryLaunchPolicy(), NullLogger<LaunchManagerService>.Instance);
            return fixture;
        }

        public ValueTask DisposeAsync() { directory.Dispose(); return ValueTask.CompletedTask; }
    }

    // Detached synthetic document; migration is already complete and discovery is never called.
    private sealed class ProjectedStore(LibraryDocument document) : ILibrarySnapshotStore
    {
        public Task<LibraryStoreRead> ReadAsync(CancellationToken cancellationToken) => Task.FromResult(new LibraryStoreRead(document, null));
        public async Task<LibraryStoreRead> UpdateAsync(Func<LibraryDocument, CancellationToken, ValueTask<LibraryDocument>> update, CancellationToken cancellationToken)
        {
            document = await update(document, cancellationToken);
            return new(document, null);
        }
    }

}
