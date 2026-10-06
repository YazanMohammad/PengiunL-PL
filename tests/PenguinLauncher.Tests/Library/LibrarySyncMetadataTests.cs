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

public sealed class LibrarySyncMetadataTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task SparseCompleteSyncPreservesSharedInstalledUriAndMetadataForBothOwners(string? missing)
    {
        await using var f = await SyncFixture.Create();
        await f.AddAccount("b");
        await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            LegacyMigrationComplete = true,
            Games = [d.Games[0] with { CoverImageUrl = "old-cover", BackgroundImageUrl = "old-background", LaunchUri = "synthetic://old" }],
            Installations = [new(SyncFixture.Game("X").Key, "", InstallationStatus.Installed, f.Clock.GetUtcNow(), false)],
            Memberships = d.Memberships.Add(d.Memberships[0] with { AppAccountId = "b", BindingId = "binding-b" })
        }), default);
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("X") with
        {
            Name = "New title", CoverImageUrl = missing, BackgroundImageUrl = missing, LaunchUri = missing, PlatformGameId = ""
        }]));
        Assert.Equal("succeeded", (await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id)).State);
        var d = (await f.Store.ReadAsync(default)).Document;
        var game = Assert.Single(new LibraryProjectionService().Project(d, f.Catalog.Accounts));
        Assert.Equal(["a", "b"], game.AssociatedAccountIds);
        Assert.Equal("New title", game.Name);
        Assert.Equal("old-cover", game.CoverImageUrl);
        Assert.Equal("old-background", game.BackgroundImageUrl);
        Assert.Equal("platform-X", game.PlatformGameId);
        Assert.Equal("synthetic://old", game.LaunchUri);
        Assert.True(game.CanPlay);
        var storage = new JsonStorageService(f.Directory.RootPath);
        var scanner = new GameScannerService(null!, f.Store, new LibraryMigration(null!, f.Store, f.Clock), new LibraryProjectionService(), f.Catalog);
        foreach (var owner in f.Catalog.Accounts)
        {
            var effects = new RecordingLaunchEffects { ActiveAccount = owner };
            var manager = new LaunchManagerService(scanner, f.Catalog, storage, effects, new LibraryLaunchPolicy(), NullLogger<LaunchManagerService>.Instance);
            Assert.True((await manager.LaunchGameAsync(new("public-X", owner.Id))).Success);
            Assert.Equal("synthetic://old", Assert.Single(effects.LaunchedGames).LaunchUri);
        }
    }

    [Theory]
    [InlineData(true, null, false, "synthetic://old", true)]
    [InlineData(true, "synthetic://untrusted", false, "synthetic://old", true)]
    [InlineData(true, "synthetic://new", true, "synthetic://new", true)]
    [InlineData(false, "synthetic://untrusted", false, "synthetic://untrusted", false)]
    [InlineData(false, null, false, "synthetic://old", false)]
    public async Task ReconcilesActionUriAndValidationAsOneUnit(bool oldValidated, string? incomingUri, bool incomingValidated, string expectedUri, bool expectedValidated)
    {
        await using var f = await SyncFixture.Create();
        await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            Games = [d.Games[0] with { LaunchUri = "synthetic://old", InstallActionValidated = oldValidated }],
            Installations = [new(SyncFixture.Game("X").Key, "", InstallationStatus.NotInstalled, f.Clock.GetUtcNow(), false)]
        }), default);
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("X") with
        {
            LaunchUri = incomingUri, InstallActionValidated = incomingValidated, CoverImageUrl = "new-cover", BackgroundImageUrl = "new-background", PlatformGameId = "new-platform"
        }]));
        Assert.Equal("succeeded", (await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id)).State);
        var d = (await f.Store.ReadAsync(default)).Document;
        var fact = Assert.Single(d.Games);
        Assert.Equal(expectedUri, fact.LaunchUri);
        Assert.Equal(expectedValidated, fact.InstallActionValidated);
        Assert.Equal("new-cover", fact.CoverImageUrl);
        Assert.Equal("new-background", fact.BackgroundImageUrl);
        Assert.Equal("new-platform", fact.PlatformGameId);
        Assert.Equal(expectedValidated, Assert.Single(new LibraryProjectionService().Project(d, f.Catalog.Accounts)).CanInstall);
    }

    [Fact]
    public async Task ReconciliationStillRejectsConflictingPublicIdentity()
    {
        await using var f = await SyncFixture.Create();
        f.Provider.Page(SyncFixture.Page([SyncFixture.Game("X") with { PublicId = "other-public" }]));
        Assert.Equal("product_conflict", (await f.Finished((await f.Coordinator.StartSyncAsync("a", default)).Id)).FailureCode);
        await f.AssertLastGood();
    }
}
