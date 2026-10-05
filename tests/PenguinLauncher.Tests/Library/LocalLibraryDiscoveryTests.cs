using System.Collections.Immutable;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public class LocalLibraryDiscoveryTests
{
    [Theory]
    [InlineData("", "123", "legacy:steam_123", false)]
    [InlineData("123", "", "123", false)]
    [InlineData("", "123", "legacy:steam_123", true)]
    public async Task MigratedPublicIdentitySurvivesProductMetadataChanges(string oldProductId, string scannedProductId, string expectedKey, bool verifiedMembership)
    {
        using var directory = new TemporaryDirectory();
        var legacyPath = Path.Combine(directory.RootPath, "state.json");
        var installPath = Path.Combine(directory.RootPath, "install");
        await new JsonStorageService(directory.RootPath).SaveAsync(new AppState
        {
            Accounts = [new("a", "A", Platform.Steam, "subject-a", true), new("b", "B", Platform.Steam, "subject-b", false)],
            Games = [new("steam_123", "Historical title", Platform.Steam, installPath, "synthetic://launch", "old-cover", null, ["a"])
            { PlatformGameId = oldProductId }]
        });
        var legacyBytes = await File.ReadAllBytesAsync(legacyPath);
        await using var store = new LibrarySnapshotStore(Path.Combine(directory.RootPath, "library"), new LibraryFileSystem(), TimeProvider.System);
        var reader = new LegacyStateReader(legacyPath);
        var migration = new LibraryMigration(reader, store, TimeProvider.System);
        await migration.EnsureAsync(default);
        if (verifiedMembership)
        {
            await store.UpdateAsync((document, _) => ValueTask.FromResult(document with
            {
                Bindings = [new("steam-binding", "a", Platform.Steam, "synthetic", "subject-a", 0, BindingState.Connected)],
                Memberships = document.Memberships.Add(new(new(Platform.Steam, expectedKey), "a", "steam-binding", "subject-a",
                    MembershipEvidence.AuthenticatedLibrary, DateTimeOffset.UtcNow, "verified-revision"))
            }), default);
        }
        Assert.Equal(expectedKey, Assert.Single((await store.ReadAsync(default)).Document.Games).Key.ProductId);
        var scanner = new OutcomeScanner
        {
            ScannerPlatform = Platform.Steam,
            Games = [new("steam_123", "Updated title", Platform.Steam, installPath, "synthetic://launch", null, "new-background", ["b"])
            { PlatformGameId = scannedProductId }]
        };
        var discovery = new LocalLibraryDiscovery([scanner], new FixedProbe(InstallationStatus.Installed), store,
            migration, new StoredAccountCatalog(reader), new(), TimeProvider.System);

        for (var refresh = 0; refresh < 2; refresh++)
        {
            var game = Assert.Single(await discovery.RefreshAsync(default));
            Assert.Equal("steam_123", game.Id);
            Assert.Equal("Updated title", game.Name);
            Assert.Equal("123", game.PlatformGameId);
            Assert.Equal("old-cover", game.CoverImageUrl);
            Assert.Equal("new-background", game.BackgroundImageUrl);
            Assert.True(game.IsInstalled);
            if (verifiedMembership)
            {
                Assert.Equal(["a"], game.AssociatedAccountIds);
                Assert.Equal(MembershipEvidence.AuthenticatedLibrary, Assert.Single(game.Memberships).Evidence);
            }
            else
            {
                Assert.Empty(game.AssociatedAccountIds);
                Assert.Empty(game.Memberships);
            }
            var document = (await store.ReadAsync(default)).Document;
            var fact = Assert.Single(document.Games);
            Assert.Equal(new GameKey(Platform.Steam, expectedKey), fact.Key);
            var installation = Assert.Single(document.Installations);
            Assert.Equal(fact.Key, installation.Key);
            Assert.Equal(installPath, installation.InstallPath);
            Assert.Equal(InstallationStatus.Installed, installation.Status);
            Assert.Equal(["a", "b"], document.Memberships.Where(m => m.Evidence == MembershipEvidence.Inferred).Select(m => m.AppAccountId));
            Assert.Equal(verifiedMembership ? 3 : 2, document.Memberships.Length);
            Assert.All(document.Memberships, m => Assert.Equal(fact.Key, m.Key));
            Assert.Equal(MembershipEvidence.Inferred, document.Memberships.Single(m => m.AppAccountId == "b").Evidence);
            if (verifiedMembership)
                Assert.Equal("verified-revision", document.Memberships.Single(m => m.Evidence == MembershipEvidence.AuthenticatedLibrary).SourceRevision);
            else
                Assert.Empty(document.Bindings);
        }
        Assert.Equal(legacyBytes, await File.ReadAllBytesAsync(legacyPath));
    }

    [Fact]
    public async Task EnrichedProductKeyOccupiedByDifferentCardFailsWithoutCommit()
    {
        using var directory = new TemporaryDirectory();
        var legacyPath = Path.Combine(directory.RootPath, "state.json");
        await new JsonStorageService(directory.RootPath).SaveAsync(new AppState
        {
            Accounts = [new("a", "A", Platform.Steam, "subject-a", true)],
            Games = [new("steam_123", "Legacy card", Platform.Steam, "", null, null, null, ["a"]),
                new("other-public", "Established card", Platform.Steam, "", null, null, null, []) { PlatformGameId = "123" }]
        });
        var root = Path.Combine(directory.RootPath, "library");
        await using var store = new LibrarySnapshotStore(root, new LibraryFileSystem(), TimeProvider.System);
        var reader = new LegacyStateReader(legacyPath);
        var migration = new LibraryMigration(reader, store, TimeProvider.System);
        await migration.EnsureAsync(default);
        var bytes = await File.ReadAllBytesAsync(Path.Combine(root, "library-v1.json"));
        var scanner = new OutcomeScanner
        {
            ScannerPlatform = Platform.Steam,
            Games = [new("steam_123", "Ambiguous replacement", Platform.Steam, "", null, null, null, ["a"]) { PlatformGameId = "123" }]
        };
        var discovery = new LocalLibraryDiscovery([scanner], new FixedProbe(InstallationStatus.Unknown), store,
            migration, new StoredAccountCatalog(reader), new(), TimeProvider.System);

        var error = await Assert.ThrowsAsync<LibraryProjectionException>(() => discovery.RefreshAsync(default));

        Assert.Equal("invalid_identity", error.Error.Code);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(Path.Combine(root, "library-v1.json")));
        Assert.All(new LibraryProjectionService().Project((await store.ReadAsync(default)).Document, await new StoredAccountCatalog(reader).ReadAsync(default)),
            game => Assert.Empty(game.AssociatedAccountIds));
    }

    [Fact]
    public async Task PublicIdentityNeverMatchesAcrossPlatforms()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Unknown, LocalScanStates.Partial);
        fixture.Scanner.ScannerPlatform = Platform.Steam;
        fixture.Scanner.Games = [new("epic-a", "Same public ID", Platform.Steam, fixture.PathB, null, null, null, []) { PlatformGameId = "123" }];
        var before = (await fixture.Store.ReadAsync(default)).Document.Revision;
        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => fixture.Discovery.RefreshAsync(default));
        Assert.Equal("storage_corrupt", error.Code);
        var document = (await fixture.Store.ReadAsync(default)).Document;
        Assert.Equal(before, document.Revision);
        Assert.Equal(Platform.Epic, Assert.Single(document.Games).Key.Platform);
        Assert.Equal(["a"], Assert.Single(new LibraryProjectionService().Project(document, await fixture.Catalog.ReadAsync(default))).AssociatedAccountIds);
    }

    [Fact]
    public async Task PublicIdentityIsCaseSensitiveAndNeverMatchesByTitle()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Installed, LocalScanStates.Partial);
        fixture.Scanner.Games = [new("EPIC-A", "A", Platform.Epic, fixture.PathB, null, null, null, [])];
        var games = await fixture.Discovery.RefreshAsync(default);
        Assert.Equal(2, games.Length);
        Assert.Equal(["a"], games.Single(g => g.Id == "epic-a").AssociatedAccountIds);
        Assert.Empty(games.Single(g => g.Id == "EPIC-A").AssociatedAccountIds);
        Assert.Equal(2, (await fixture.Store.ReadAsync(default)).Document.Games.Length);
    }

    [Fact]
    public async Task PhysicalProbeDistinguishesExistingAndKnownMissingPaths()
    {
        using var directory = new TemporaryDirectory();
        var probe = new InstallationProbe();
        Assert.Equal(InstallationStatus.Installed, await probe.CheckAsync(directory.RootPath, default));
        Assert.Equal(InstallationStatus.NotInstalled, await probe.CheckAsync(Path.Combine(directory.RootPath, "missing", "game"), default));
        Assert.Equal(InstallationStatus.Unknown, await probe.CheckAsync("relative-unknown", default));
        Assert.Equal(InstallationStatus.Unknown, await probe.CheckAsync("", default));
    }

    [Fact]
    public async Task UnavailableDriveBecomesUnknown()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Unknown, LocalScanStates.Unavailable);
        var game = Assert.Single(await fixture.Discovery.RefreshAsync(default));
        Assert.False(game.IsInstalled);
        Assert.Equal(InstallationStatus.Unknown, game.InstallationStatus);
        Assert.Equal(["a"], game.AssociatedAccountIds);
        Assert.True(Assert.Single((await fixture.Store.ReadAsync(default)).Document.Installations).IsStale);
    }

    [Fact]
    public async Task AccessDeniedIsNotAbsence()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Unknown, LocalScanStates.Error);
        Assert.Equal(InstallationStatus.Unknown, Assert.Single(await fixture.Discovery.RefreshAsync(default)).InstallationStatus);
    }

    [Fact]
    public async Task SuccessfulAbsenceRemovesInstallNotMembership()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.NotInstalled, LocalScanStates.Partial);
        var game = Assert.Single(await fixture.Discovery.RefreshAsync(default));
        Assert.Equal(InstallationStatus.NotInstalled, game.InstallationStatus);
        Assert.Equal(["a"], game.AssociatedAccountIds);
    }

    [Fact]
    public async Task PartialEmptyScanDoesNotClearOtherLocations()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Installed, LocalScanStates.Partial);
        var game = Assert.Single(await fixture.Discovery.RefreshAsync(default));
        Assert.True(game.IsInstalled);
        Assert.Equal(fixture.PathA, game.InstallPath);
    }

    [Fact]
    public async Task CompleteCoveredRootOnlyChangesThatRoot()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Installed, LocalScanStates.Complete);
        var keyB = new GameKey(Platform.Epic, "legacy:epic-b");
        await fixture.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            Games = d.Games.Add(new(keyB, "epic-b", "B", null, null, null, false)),
            Installations = d.Installations.Add(new(keyB, fixture.PathB, InstallationStatus.Installed, DateTimeOffset.UtcNow, false))
        }), default);
        var games = await fixture.Discovery.RefreshAsync(default);
        Assert.Equal(InstallationStatus.NotInstalled, games.Single(g => g.Id == "epic-a").InstallationStatus);
        Assert.Equal(InstallationStatus.Installed, games.Single(g => g.Id == "epic-b").InstallationStatus);
    }

    [Fact]
    public async Task SkippedLauncherDoesNotEraseAccountLibrary()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Unknown, LocalScanStates.Partial, false);
        Assert.Equal(["a"], Assert.Single(await fixture.Discovery.RefreshAsync(default)).AssociatedAccountIds);
        Assert.Equal(0, fixture.Scanner.Calls);
    }

    [Fact]
    public async Task FailedLocalScanRetainsOnlineLibrary()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Unknown, LocalScanStates.Error);
        fixture.Scanner.Throw = true;
        var game = Assert.Single(await fixture.Discovery.RefreshAsync(default));
        Assert.Equal("epic-a", game.Id);
        Assert.Equal(["a"], game.AssociatedAccountIds);
    }

    [Fact]
    public async Task LocalHintsAreInferredAndLegacyBytesStayUntouched()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Installed, LocalScanStates.Partial);
        fixture.Scanner.Games = [new("steam-public", " ", Platform.Steam, fixture.PathB, "synthetic://launch", "cover", "background", ["a"])
        { PlatformGameId = "123" }];
        fixture.Scanner.ScannerPlatform = Platform.Steam;
        var bytes = await File.ReadAllBytesAsync(fixture.StatePath);
        var games = await fixture.Discovery.RefreshAsync(default);
        var steam = games.Single(g => g.Id == "steam-public");
        Assert.Empty(steam.AssociatedAccountIds);
        Assert.Equal("123", steam.PlatformGameId);
        Assert.Equal(" ", steam.Name);
        var document = (await fixture.Store.ReadAsync(default)).Document;
        Assert.Contains(document.Games, g => g.Key == new GameKey(Platform.Steam, "123"));
        Assert.Contains(document.Memberships, m => m.Key.Platform == Platform.Steam && m.Evidence == MembershipEvidence.Inferred);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(fixture.StatePath));
    }

    [Fact]
    public async Task CancellationDoesNotCommitPartialScan()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Installed, LocalScanStates.Partial);
        using var source = new CancellationTokenSource();
        source.Cancel();
        var before = (await fixture.Store.ReadAsync(default)).Document.Revision;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fixture.Discovery.RefreshAsync(source.Token));
        Assert.Equal(before, (await fixture.Store.ReadAsync(default)).Document.Revision);
    }

    [Theory]
    [InlineData(LocalScanStates.Error)]
    [InlineData(LocalScanStates.Unavailable)]
    [InlineData("unknown-state")]
    public async Task UnsuccessfulPayloadCannotReplaceMetadata(string state)
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Unknown, state);
        fixture.Scanner.Games = [new("epic-a", "Incorrect replacement", Platform.Epic, fixture.PathB, null, null, null, [])];
        var game = Assert.Single(await fixture.Discovery.RefreshAsync(default));
        Assert.Equal("A", game.Name);
        Assert.Equal(fixture.PathA, game.InstallPath);
        Assert.Equal(["a"], game.AssociatedAccountIds);
    }

    [Fact]
    public async Task CorruptAccountsFailBeforeScanOrLibraryMutation()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Installed, LocalScanStates.Partial);
        var before = (await fixture.Store.ReadAsync(default)).Document.Revision;
        await File.WriteAllTextAsync(fixture.StatePath, "{\"accounts\":null}");
        await Assert.ThrowsAsync<LegacyStateReadException>(() => fixture.Discovery.RefreshAsync(default));
        Assert.Equal(0, fixture.Scanner.Calls);
        Assert.Equal(before, (await fixture.Store.ReadAsync(default)).Document.Revision);
    }

    [Fact]
    public async Task StableSteamIdentityRetainsPublicIdAndValidatedAction()
    {
        await using var fixture = await Fixture.Create(InstallationStatus.Installed, LocalScanStates.Partial);
        var key = new GameKey(Platform.Steam, "123");
        await fixture.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            Games = d.Games.Add(new(key, "established-public", "Older title", null, null, "validated://action", true)
            { PlatformGameId = "123" })
        }), default);
        fixture.Scanner.ScannerPlatform = Platform.Steam;
        fixture.Scanner.Games = [new("different-local-public", "Updated title", Platform.Steam, fixture.PathB, "local://action", "cover", null, ["a"])
        { PlatformGameId = "123" }];
        var game = (await fixture.Discovery.RefreshAsync(default)).Single(g => g.Platform == Platform.Steam);
        Assert.Equal("established-public", game.Id);
        Assert.Equal("Updated title", game.Name);
        Assert.Equal("validated://action", game.LaunchUri);
        Assert.Empty(game.AssociatedAccountIds);
    }

    internal sealed class Fixture : IAsyncDisposable
    {
        private readonly TemporaryDirectory directory = new();
        public string StatePath => System.IO.Path.Combine(directory.RootPath, "state.json");
        public string PathA => System.IO.Path.Combine(directory.RootPath, "drive-a", "game");
        public string PathB => System.IO.Path.Combine(directory.RootPath, "drive-b", "game");
        public LibrarySnapshotStore Store { get; }
        public OutcomeScanner Scanner { get; } = new();
        public LocalLibraryDiscovery Discovery { get; private set; } = null!;
        public LibraryMigration Migration { get; private set; } = null!;
        public StoredAccountCatalog Catalog { get; private set; } = null!;
        public Fixture() => Store = new(System.IO.Path.Combine(directory.RootPath, "library"), new LibraryFileSystem(), TimeProvider.System);
        public static async Task<Fixture> Create(InstallationStatus probeStatus, string outcome, bool launcherInstalled = true)
        {
            var f = new Fixture();
            await new JsonStorageService(f.directory.RootPath).SaveAsync(new AppState { Accounts = [new("a", "A", Platform.Epic, "subject-a", true)] });
            var key = new GameKey(Platform.Epic, "legacy:epic-a");
            await f.Store.UpdateAsync((d, _) => ValueTask.FromResult(d with
            {
                LegacyMigrationComplete = true,
                Games = [new(key, "epic-a", "A", null, null, "synthetic://launch", true) { PlatformGameId = "opaque" }],
                Installations = [new(key, f.PathA, InstallationStatus.Installed, DateTimeOffset.UtcNow, false)],
                Bindings = [new("binding-a", "a", Platform.Epic, "synthetic", "subject-a", 0, BindingState.Connected)],
                Memberships = [new(key, "a", "binding-a", "subject-a", MembershipEvidence.AuthenticatedLibrary, DateTimeOffset.UtcNow, "revision-a")]
            }), default);
            f.Scanner.State = outcome;
            f.Scanner.LauncherInstalled = launcherInstalled;
            f.Scanner.Roots = [System.IO.Path.GetDirectoryName(f.PathA)!];
            var reader = new LegacyStateReader(f.StatePath);
            f.Catalog = new(reader);
            f.Migration = new(reader, f.Store, TimeProvider.System);
            f.Discovery = new([f.Scanner], new FixedProbe(probeStatus), f.Store, f.Migration, f.Catalog, new(), TimeProvider.System);
            return f;
        }
        public async ValueTask DisposeAsync() { await Store.DisposeAsync(); directory.Dispose(); }
    }

    internal sealed class FixedProbe(InstallationStatus status) : IInstallationProbe
    {
        public Task<InstallationStatus> CheckAsync(string path, CancellationToken ct) { ct.ThrowIfCancellationRequested(); return Task.FromResult(status); }
    }

    internal sealed class OutcomeScanner : IGameScanner, IOutcomeGameScanner
    {
        public Platform ScannerPlatform { get; set; } = Platform.Epic;
        public Platform Platform => ScannerPlatform;
        public bool LauncherInstalled { get; set; } = true;
        public bool Throw { get; set; }
        public int Calls { get; private set; }
        public string State { get; set; } = LocalScanStates.Partial;
        public ImmutableArray<Game> Games { get; set; } = [];
        public ImmutableArray<string> Roots { get; set; } = [];
        public bool IsInstalled() => LauncherInstalled;
        public Task<List<Game>> ScanAsync() => throw new InvalidOperationException("Outcome seam must be used");
        public Task<LocalScanOutcome> ScanOutcomeAsync(CancellationToken ct)
        {
            Calls++;
            ct.ThrowIfCancellationRequested();
            if (Throw) throw new IOException("Synthetic scanner failure");
            return Task.FromResult(new LocalScanOutcome(Platform, State, Games, Roots));
        }
    }
}
