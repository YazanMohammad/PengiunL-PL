using PenguinLauncher.Models;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Storage;

public class IsolatedStorageTests
{
    [Fact]
    public async Task ExplicitDirectoryKeepsSavedStateInsideTheFixture()
    {
        using var directory = new TemporaryDirectory();
        var constructor = typeof(JsonStorageService).GetConstructor([typeof(string)]);
        Assert.NotNull(constructor);
        var storage = (JsonStorageService)constructor.Invoke([directory.RootPath]);
        var state = new AppState
        {
            Accounts = [new Account("steam_test", "Test profile", Platform.Steam, "test", false)]
        };

        await storage.SaveAsync(state);
        var secondStorage = (JsonStorageService)constructor.Invoke([directory.RootPath]);
        var loaded = await secondStorage.LoadAsync();

        Assert.Equal("steam_test", Assert.Single(loaded.Accounts).Id);
        Assert.True(File.Exists(Path.Combine(directory.RootPath, "state.json")));
        Assert.Single(Directory.GetFiles(directory.RootPath));
    }
}
