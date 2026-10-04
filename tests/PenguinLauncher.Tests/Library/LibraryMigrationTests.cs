using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public class LibraryMigrationTests
{
    [Fact]
    public async Task MigrationNeverPromotesLegacyOwnersOrWritesLegacyState()
    {
        using var directory = new TemporaryDirectory();
        var stateFile = Path.Combine(directory.RootPath, "state.json");
        await new JsonStorageService(directory.RootPath).SaveAsync(LibraryTestData.LegacyState());
        var legacyBytes = await File.ReadAllBytesAsync(stateFile);
        var sessionFile = Path.Combine(directory.RootPath, "synthetic-session.backup");
        var metadataFile = Path.Combine(directory.RootPath, "synthetic-metadata.cache");
        await File.WriteAllTextAsync(sessionFile, "synthetic private session bytes");
        await File.WriteAllTextAsync(metadataFile, "synthetic cached metadata bytes");
        await using var store = new LibrarySnapshotStore(Path.Combine(directory.RootPath, "library"), new LibraryFileSystem(), TimeProvider.System);

        var clock = new ManualLibraryTimeProvider();
        await new LibraryMigration(new LegacyStateReader(stateFile), store, clock).EnsureAsync(default);

        var migrated = (await store.ReadAsync(default)).Document;
        Assert.True(migrated.LegacyMigrationComplete);
        var game = Assert.Single(migrated.Games);
        Assert.Equal("legacy:epic-public-a", game.Key.ProductId);
        Assert.Equal("epic-public-a", game.PublicId);
        Assert.Equal("opaque-product-a", game.PlatformGameId);
        Assert.Equal("synthetic-cover", game.CoverImageUrl);
        Assert.Equal("synthetic-background", game.BackgroundImageUrl);
        Assert.Equal("synthetic://launch", game.LaunchUri);
        Assert.False(game.InstallActionValidated);
        Assert.Equal(["account-a", "account-b"], migrated.Memberships.Select(m => m.AppAccountId));
        Assert.All(migrated.Memberships, m =>
        {
            Assert.Equal(MembershipEvidence.Inferred, m.Evidence);
            Assert.Null(m.BindingId);
            Assert.Null(m.Subject);
            Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), m.ObservedAt);
        });
        Assert.Empty(migrated.Bindings);
        var installation = Assert.Single(migrated.Installations);
        Assert.Equal(InstallationStatus.Unknown, installation.Status);
        Assert.True(installation.IsStale);
        Assert.Equal("historical-install", installation.InstallPath);
        Assert.Equal(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero), installation.ObservedAt);
        var projected = Assert.Single(new LibraryProjectionService().Project(migrated, [.. LibraryTestData.LegacyState().Accounts]));
        Assert.Empty(projected.AssociatedAccountIds);
        Assert.Empty(projected.Memberships);
        Assert.False(projected.CanPlay);
        Assert.False(projected.CanInstall);
        Assert.Equal(legacyBytes, await File.ReadAllBytesAsync(stateFile));
        Assert.Equal("synthetic private session bytes", await File.ReadAllTextAsync(sessionFile));
        Assert.Equal("synthetic cached metadata bytes", await File.ReadAllTextAsync(metadataFile));
    }

    [Fact]
    public async Task SecondMigrationDoesNotReimportChangedLegacyHints()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.RootPath, "state.json");
        await new JsonStorageService(directory.RootPath).SaveAsync(LibraryTestData.LegacyState());
        await using var store = CreateStore(directory);
        var migration = new LibraryMigration(new LegacyStateReader(path), store, TimeProvider.System);
        await migration.EnsureAsync(default);
        var first = (await store.ReadAsync(default)).Document;
        Assert.True(first.LegacyMigrationComplete);
        var primary = Path.Combine(directory.RootPath, "library", "library-v1.json");
        var bytes = await File.ReadAllBytesAsync(primary);
        var changed = LibraryTestData.LegacyState();
        changed.Games[0].AssociatedAccountIds.Add("new-blanket-hint");
        changed.Games.Add(LibraryTestData.Game("old-writer-new-game"));
        await new JsonStorageService(directory.RootPath).SaveAsync(changed);

        await migration.EnsureAsync(default);
        Assert.Equal(first.Revision, (await store.ReadAsync(default)).Document.Revision);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(primary));
        // Even a later corrupt legacy write is never read after the durable marker.
        await File.WriteAllTextAsync(path, "{\"accounts\":[");
        await migration.EnsureAsync(default);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(primary));
    }

    [Fact]
    public async Task FailedMigrationDoesNotMarkComplete()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.RootPath, "state.json");
        await new JsonStorageService(directory.RootPath).SaveAsync(LibraryTestData.LegacyState());
        var files = new FaultingLibraryFileSystem { FailCommit = true };
        await using var store = CreateStore(directory, files);
        var migration = new LibraryMigration(new LegacyStateReader(path), store, TimeProvider.System);
        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => migration.EnsureAsync(default));
        Assert.Equal("storage_write_failed", error.Code);
        var failed = (await store.ReadAsync(default)).Document;
        Assert.False(failed.LegacyMigrationComplete);
        Assert.Equal(0, failed.Revision);
        Assert.Empty(failed.Games);

        files.FailCommit = false;
        await migration.EnsureAsync(default);
        var retry = (await store.ReadAsync(default)).Document;
        Assert.True(retry.LegacyMigrationComplete);
        Assert.Equal(1, retry.Revision);
        Assert.Single(retry.Games);
    }

    [Fact]
    public async Task FailedLegacyReadLeavesMigrationRetryable()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.RootPath, "state.json");
        await File.WriteAllTextAsync(path, "{\"accounts\":[");
        await using var store = CreateStore(directory);
        var migration = new LibraryMigration(new LegacyStateReader(path), store, TimeProvider.System);
        await Assert.ThrowsAsync<LegacyStateReadException>(() => migration.EnsureAsync(default));
        Assert.False((await store.ReadAsync(default)).Document.LegacyMigrationComplete);
        Assert.False(File.Exists(Path.Combine(directory.RootPath, "library", "library-v1.json")));
        await new JsonStorageService(directory.RootPath).SaveAsync(LibraryTestData.LegacyState());

        await migration.EnsureAsync(default);
        Assert.True((await store.ReadAsync(default)).Document.LegacyMigrationComplete);
        Assert.Single((await store.ReadAsync(default)).Document.Games);
    }

    [Fact]
    public async Task UnknownIdStaysSeparate()
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Games = [LibraryTestData.Game("epic-a", platformGameId: "SameOpaque"),
            LibraryTestData.Game("epic-b", platformGameId: "SameOpaque"),
            LibraryTestData.Game("ea-a", Platform.EA, "SameOpaque")];
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        await using var store = CreateStore(directory);
        await new LibraryMigration(new LegacyStateReader(Path.Combine(directory.RootPath, "state.json")), store, TimeProvider.System).EnsureAsync(default);
        var result = (await store.ReadAsync(default)).Document;
        Assert.Equal(3, result.Games.Length);
        Assert.Equal(["legacy:epic-a", "legacy:epic-b", "legacy:ea-a"], result.Games.Select(g => g.Key.ProductId));
        Assert.Equal([Platform.Epic, Platform.Epic, Platform.EA], result.Games.Select(g => g.Key.Platform));
        Assert.All(result.Games, g => Assert.Equal("SameOpaque", g.PlatformGameId));
    }

    [Theory]
    [InlineData(Platform.Steam, "12345", "12345")]
    [InlineData(Platform.Steam, "00123", "00123")]
    [InlineData(Platform.Steam, "１２３", "legacy:public-id")]
    [InlineData(Platform.Steam, "steam_123", "legacy:public-id")]
    [InlineData(Platform.Steam, "", "legacy:public-id")]
    [InlineData(Platform.Riot, "valorant", "valorant")]
    [InlineData(Platform.Riot, "league_of_legends", "league_of_legends")]
    [InlineData(Platform.Riot, "lor", "lor")]
    [InlineData(Platform.Riot, "VALORANT", "legacy:public-id")]
    [InlineData(Platform.Riot, "unknown", "legacy:public-id")]
    [InlineData(Platform.Epic, "12345", "legacy:public-id")]
    [InlineData(Platform.EA, "12345", "legacy:public-id")]
    public async Task OnlyEstablishedMetadataIdsUseStableKeys(Platform platform, string metadataId, string expectedKey)
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Games = [LibraryTestData.Game("public-id", platform, metadataId)];
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        await using var store = CreateStore(directory);
        await new LibraryMigration(new LegacyStateReader(Path.Combine(directory.RootPath, "state.json")), store, TimeProvider.System).EnsureAsync(default);
        var game = Assert.Single((await store.ReadAsync(default)).Document.Games);
        Assert.Equal(expectedKey, game.Key.ProductId);
        Assert.Equal("public-id", game.PublicId);
        Assert.Equal(metadataId, game.PlatformGameId);
    }

    [Fact]
    public async Task OldWriterCannotOverwriteLibraryMembership()
    {
        using var directory = new TemporaryDirectory();
        var legacy = new JsonStorageService(directory.RootPath);
        await legacy.SaveAsync(LibraryTestData.LegacyState());
        await using var store = CreateStore(directory);
        await new LibraryMigration(new LegacyStateReader(Path.Combine(directory.RootPath, "state.json")), store, TimeProvider.System).EnsureAsync(default);
        var primary = Path.Combine(directory.RootPath, "library", "library-v1.json");
        var bytes = await File.ReadAllBytesAsync(primary);

        await legacy.SaveAsync(new AppState());

        Assert.Equal(bytes, await File.ReadAllBytesAsync(primary));
        var read = (await store.ReadAsync(default)).Document;
        Assert.Single(read.Games);
        Assert.Equal(["account-a", "account-b"], read.Memberships.Select(m => m.AppAccountId));
        Assert.True(read.LegacyMigrationComplete);
    }

    private static LibrarySnapshotStore CreateStore(TemporaryDirectory directory, ILibraryFileSystem? files = null) =>
        new(Path.Combine(directory.RootPath, "library"), files ?? new LibraryFileSystem(), TimeProvider.System);

    [Fact]
    public async Task MissingLegacyFileCompletesAnEmptyMigrationOnce()
    {
        using var directory = new TemporaryDirectory();
        await using var store = CreateStore(directory);
        var path = Path.Combine(directory.RootPath, "state.json");
        var migration = new LibraryMigration(new LegacyStateReader(path), store, TimeProvider.System);
        await migration.EnsureAsync(default);
        await migration.EnsureAsync(default);
        var read = (await store.ReadAsync(default)).Document;
        Assert.True(read.LegacyMigrationComplete);
        Assert.Equal(1, read.Revision);
        Assert.Empty(read.Games);
        Assert.False(File.Exists(path));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConflictingLegacyIdentityFailsWithoutCommitting(bool duplicateStableKey)
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Games = duplicateStableKey
            ? [LibraryTestData.Game("steam-a", Platform.Steam, "123"), LibraryTestData.Game("steam-b", Platform.Steam, "123")]
            : [LibraryTestData.Game("same-public", Platform.Steam, "123"), LibraryTestData.Game("same-public", Platform.Epic, "123")];
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        var path = Path.Combine(directory.RootPath, "state.json");
        var bytes = await File.ReadAllBytesAsync(path);
        await using var store = CreateStore(directory);
        var error = await Assert.ThrowsAsync<LibraryStoreException>(() => new LibraryMigration(new LegacyStateReader(path), store, TimeProvider.System).EnsureAsync(default));
        Assert.Equal("storage_corrupt", error.Code);
        Assert.False((await store.ReadAsync(default)).Document.LegacyMigrationComplete);
        Assert.Equal(0, (await store.ReadAsync(default)).Document.Revision);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task LegacyHintsWithUnknownAccountsAreRetainedWithoutCreatingBindings()
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Accounts.Clear();
        state.Games[0].AssociatedAccountIds.Add("ACCOUNT-A");
        state.Games[0] = state.Games[0] with { IsInstalled = false };
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        await using var store = CreateStore(directory);
        await new LibraryMigration(new LegacyStateReader(Path.Combine(directory.RootPath, "state.json")), store, TimeProvider.System).EnsureAsync(default);
        var result = (await store.ReadAsync(default)).Document;
        Assert.Equal(["account-a", "account-b"], result.Memberships.Select(m => m.AppAccountId));
        Assert.Empty(result.Bindings);
        Assert.Equal(InstallationStatus.Unknown, Assert.Single(result.Installations).Status);
        Assert.Empty(Assert.Single(new LibraryProjectionService().Project(result, [])).AssociatedAccountIds);
    }

    [Fact]
    public async Task LegacyPublicIdsNeverBecomeFilePaths()
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Games = [LibraryTestData.Game("../../outside-file")];
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        await using var store = CreateStore(directory);
        await new LibraryMigration(new LegacyStateReader(Path.Combine(directory.RootPath, "state.json")), store, TimeProvider.System).EnsureAsync(default);
        var game = Assert.Single((await store.ReadAsync(default)).Document.Games);
        Assert.Equal("../../outside-file", game.PublicId);
        Assert.Equal("legacy:../../outside-file", game.Key.ProductId);
        Assert.Equal(["library-v1.json", "library-v1.lock"], Directory.GetFiles(Path.Combine(directory.RootPath, "library")).Select(Path.GetFileName).Order());
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t\r\n ")]
    public async Task BlankGameTitlesMigrateAndProjectVerbatim(string title)
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Games[0] = state.Games[0] with { Name = title };
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        var path = Path.Combine(directory.RootPath, "state.json");
        var bytes = await File.ReadAllBytesAsync(path);
        await using var store = CreateStore(directory);

        await new LibraryMigration(new LegacyStateReader(path), store, TimeProvider.System).EnsureAsync(default);

        var migrated = (await store.ReadAsync(default)).Document;
        Assert.True(migrated.LegacyMigrationComplete);
        var fact = Assert.Single(migrated.Games);
        Assert.Equal(title, fact.Name);
        Assert.Equal("epic-public-a", fact.PublicId);
        Assert.Equal("legacy:epic-public-a", fact.Key.ProductId);
        var projected = Assert.Single(new LibraryProjectionService().Project(migrated, [.. state.Accounts]));
        Assert.Equal(title, projected.Name);
        Assert.Empty(projected.AssociatedAccountIds);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task NullGameTitleNeverMarksMigrationComplete()
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Games[0] = state.Games[0] with { Name = null! };
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        var path = Path.Combine(directory.RootPath, "state.json");
        var bytes = await File.ReadAllBytesAsync(path);
        await using var store = CreateStore(directory);
        var error = await Assert.ThrowsAsync<LegacyStateReadException>(() => new LibraryMigration(new LegacyStateReader(path), store, TimeProvider.System).EnsureAsync(default));
        Assert.Equal("legacy_state_corrupt", error.Code);
        Assert.False((await store.ReadAsync(default)).Document.LegacyMigrationComplete);
        Assert.Equal(0, (await store.ReadAsync(default)).Document.Revision);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }
}
