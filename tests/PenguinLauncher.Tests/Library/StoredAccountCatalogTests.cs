using Microsoft.Extensions.DependencyInjection;
using PenguinLauncher.Services.AccountSwapper;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public class StoredAccountCatalogTests
{
    [Fact]
    public async Task InjectedLegacyRootWritesOnlyTemporaryDirectory()
    {
        using var directory = new TemporaryDirectory();
        var root = Path.Combine(directory.RootPath, "legacy");
        var storage = new JsonStorageService(root);
        await storage.SaveAsync(LibraryTestData.LegacyState());

        Assert.Equal([Path.Combine(root, "state.json")], Directory.GetFiles(directory.RootPath, "*", SearchOption.AllDirectories));
        var state = await new JsonStorageService(root).LoadAsync();
        Assert.Equal("epic-public-a", Assert.Single(state.Games).Id);
        Assert.Equal(3, state.Accounts.Count);
        Assert.Equal("mapped-only", state.GameAccountMappings["epic-public-a"]);
        var json = await File.ReadAllTextAsync(Path.Combine(root, "state.json"));
        Assert.Contains("\"platform\": \"Epic\"", json);
        Assert.Contains("\"gameAccountMappings\"", json);
    }

    [Theory]
    [InlineData("{\"accounts\": [")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("{\"games\":[]}")]
    [InlineData("{\"accounts\":null}")]
    [InlineData("{\"accounts\":[null]}")]
    [InlineData("{\"accounts\":[{}]}")]
    [InlineData("{\"accounts\":[],\"games\":null}")]
    [InlineData("{\"accounts\":[],\"games\":[null]}")]
    [InlineData("{\"accounts\":[],\"gameAccountMappings\":null}")]
    [InlineData("{\"accounts\":[],\"games\":[{}]}")]
    [InlineData("{\"accounts\":[{\"id\":\"\",\"displayName\":\"Synthetic\",\"platform\":\"Epic\",\"platformUserId\":\"synthetic\",\"isActive\":false}]}")]
    [InlineData("{\"accounts\":[{\"id\":\"a\",\"displayName\":\"Synthetic\",\"platform\":99,\"platformUserId\":\"synthetic\",\"isActive\":false}]}")]
    public async Task MalformedAccountFileIsReadFailureNotDeletion(string json)
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.RootPath, "state.json");
        await File.WriteAllTextAsync(path, json);
        var catalog = new StoredAccountCatalog(new LegacyStateReader(path));

        var error = await Assert.ThrowsAsync<LegacyStateReadException>(() => catalog.ReadAsync(default));

        Assert.Equal("legacy_state_corrupt", error.Code);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(path, error.ToString());
        Assert.Equal(json, await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task ProfilesAreDetachedAndDoNotInvokeSwappers()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.RootPath, "state.json");
        var legacy = LibraryTestData.LegacyState();
        var backup = Path.Combine(directory.RootPath, "synthetic-session.backup");
        await File.WriteAllTextAsync(backup, "synthetic session bytes");
        legacy.Accounts[0] = legacy.Accounts[0] with { SessionBackupPath = backup };
        await new JsonStorageService(directory.RootPath).SaveAsync(legacy);
        var bytes = await File.ReadAllBytesAsync(path);
        var rejectingSwapper = new RejectingAccountSwapper();
        var reader = new LegacyStateReader(path);
        using var services = new ServiceCollection()
            .AddSingleton<IAccountSwapper>(rejectingSwapper)
            .AddSingleton<ILegacyStateReader>(reader)
            .AddSingleton<IStoredAccountCatalog, StoredAccountCatalog>()
            .BuildServiceProvider();
        var catalog = services.GetRequiredService<IStoredAccountCatalog>();

        var first = await catalog.ReadAsync(default);
        Assert.Equal(3, first.Length);
        Assert.Equal(backup, first[0].SessionBackupPath);
        Assert.Equal(legacy.Accounts[0].LastLogin, first[0].LastLogin);
        var replaced = first.SetItem(0, first[0] with { DisplayName = "Changed outside catalog" });
        Assert.Equal("Changed outside catalog", replaced[0].DisplayName);
        var detachedState = await reader.ReadAsync(default);
        detachedState.Accounts.Clear();
        detachedState.Games.Clear();
        detachedState.GameAccountMappings.Clear();
        var next = await catalog.ReadAsync(default);
        Assert.Equal(3, next.Length);
        Assert.Equal("Synthetic profile", next[0].DisplayName);
        Assert.NotSame(first[0], next[0]);
        Assert.Single((await reader.ReadAsync(default)).Games);
        Assert.Single((await reader.ReadAsync(default)).GameAccountMappings);
        Assert.Equal(0, rejectingSwapper.OperationCalls);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
        Assert.Equal("synthetic session bytes", await File.ReadAllTextAsync(backup));
    }

    [Fact]
    public async Task DuplicateProfileIdsFailRatherThanChooseAnIdentity()
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Accounts = [LibraryTestData.Account("account-a"), LibraryTestData.Account("ACCOUNT-A")];
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        var error = await Assert.ThrowsAsync<LegacyStateReadException>(() => new StoredAccountCatalog(
            new LegacyStateReader(Path.Combine(directory.RootPath, "state.json"))).ReadAsync(default));
        Assert.Equal("legacy_state_corrupt", error.Code);
    }

    [Fact]
    public async Task PresentEmptyAccountsAreValidWithoutOptionalGameContainers()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.RootPath, "state.json");
        await File.WriteAllTextAsync(path, "{\"accounts\":[]}");
        var state = await new LegacyStateReader(path).ReadAsync(default);
        Assert.Empty(state.Accounts);
        Assert.Empty(state.Games);
        Assert.Empty(state.GameAccountMappings);
        Assert.Empty(await new StoredAccountCatalog(new LegacyStateReader(path)).ReadAsync(default));
    }

    [Fact]
    public async Task EmptyDisplayAndPlatformUserStringsDoNotInvalidateProfiles()
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Accounts = [LibraryTestData.Account() with { DisplayName = "", PlatformUserId = "" }];
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        var profile = Assert.Single(await new StoredAccountCatalog(new LegacyStateReader(Path.Combine(directory.RootPath, "state.json"))).ReadAsync(default));
        Assert.Equal("account-a", profile.Id);
        Assert.Equal("", profile.DisplayName);
        Assert.Equal("", profile.PlatformUserId);
    }

    [Fact]
    public async Task InaccessibleStateIsReadFailureNotDeletion()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.RootPath, "state.json");
        await new JsonStorageService(directory.RootPath).SaveAsync(LibraryTestData.LegacyState());
        await using var held = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var error = await Assert.ThrowsAsync<LegacyStateReadException>(() => new StoredAccountCatalog(new LegacyStateReader(path)).ReadAsync(default));
        Assert.Equal("legacy_state_read_failed", error.Code);
        Assert.Null(error.InnerException);
        Assert.DoesNotContain(path, error.ToString());
    }

    [Fact]
    public async Task MissingFileReturnsDetachedEmptyStateWithoutCreatingFiles()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.RootPath, "not-created", "state.json");
        var reader = new LegacyStateReader(path);
        var first = await reader.ReadAsync(default);
        first.Accounts.Add(LibraryTestData.Account());
        var next = await reader.ReadAsync(default);
        Assert.Empty(next.Accounts);
        Assert.Empty(next.Games);
        Assert.Empty(next.GameAccountMappings);
        Assert.Empty(await new StoredAccountCatalog(reader).ReadAsync(default));
        Assert.Empty(Directory.GetFileSystemEntries(directory.RootPath));
    }

    [Fact]
    public async Task CallerCancellationIsNotReportedAsCorruptionOrDeletion()
    {
        using var directory = new TemporaryDirectory();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var reader = new LegacyStateReader(Path.Combine(directory.RootPath, "state.json"));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new StoredAccountCatalog(reader).ReadAsync(cancellation.Token));
        Assert.Empty(Directory.GetFileSystemEntries(directory.RootPath));
    }

    [Fact]
    public void RelativeLegacyPathIsRejected()
    {
        Assert.Throws<ArgumentException>(() => new LegacyStateReader("relative-state.json"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \t\r\n ")]
    public async Task BlankGameTitlesPreserveMetadataAndAllowPassiveProfileReads(string title)
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Games[0] = state.Games[0] with { Name = title };
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        var path = Path.Combine(directory.RootPath, "state.json");
        var bytes = await File.ReadAllBytesAsync(path);
        var reader = new LegacyStateReader(path);

        Assert.Equal(title, Assert.Single((await reader.ReadAsync(default)).Games).Name);
        var profiles = await new StoredAccountCatalog(reader).ReadAsync(default);
        Assert.Equal(["account-a", "account-b", "mapped-only"], profiles.Select(a => a.Id));
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task NullGameTitleRemainsCorruptForPassiveReads()
    {
        using var directory = new TemporaryDirectory();
        var state = LibraryTestData.LegacyState();
        state.Games[0] = state.Games[0] with { Name = null! };
        await new JsonStorageService(directory.RootPath).SaveAsync(state);
        var path = Path.Combine(directory.RootPath, "state.json");
        var bytes = await File.ReadAllBytesAsync(path);
        var error = await Assert.ThrowsAsync<LegacyStateReadException>(() => new StoredAccountCatalog(new LegacyStateReader(path)).ReadAsync(default));
        Assert.Equal("legacy_state_corrupt", error.Code);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }
}
