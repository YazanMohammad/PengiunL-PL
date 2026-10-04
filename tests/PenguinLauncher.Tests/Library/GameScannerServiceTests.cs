using Microsoft.Extensions.DependencyInjection;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Models;
using PenguinLauncher.Services.AccountSwapper;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Library;

public class GameScannerServiceTests
{
    [Fact]
    public async Task ScannerDependenciesResolveWithoutVendorCalls()
    {
        using var directory = new TemporaryDirectory();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(new JsonStorageService(directory.RootPath));
        services.AddLibraryServices();
        services.AddSingleton<ILegacyStateReader>(new LegacyStateReader(Path.Combine(directory.RootPath, "state.json")));
        services.AddSingleton<ILibrarySnapshotStore>(_ => new LibrarySnapshotStore(Path.Combine(directory.RootPath, "library"), new LibraryFileSystem(), TimeProvider.System));
        var swapper = new RecordingSwapper([], true);
        services.AddSingleton<IAccountSwapper>(swapper);
        services.AddSingleton<AccountSwapperService>();
        var scanner = new FakeScanner();
        services.AddSingleton<IGameScanner>(scanner);
        services.AddSingleton<GameScannerService>();
        await using var provider = services.BuildServiceProvider();
        Assert.NotNull(provider.GetRequiredService<GameScannerService>());
        Assert.NotNull(provider.GetRequiredService<LocalLibraryDiscovery>());
        Assert.Empty(await provider.GetRequiredService<GameScannerService>().GetGamesAsync());
        Assert.Equal(0, scanner.Calls);
        Assert.Equal(0, swapper.Calls);
    }

    [Fact]
    public async Task ScanDoesNotAssignAllPlatformAccounts()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        await storage.SaveAsync(new AppState { Accounts = Profiles() });
        var swapper = new RecordingSwapper(Profiles());
        await using var provider = Create(directory.RootPath, swapper);
        var service = provider.GetRequiredService<GameScannerService>();
        Assert.Empty(Assert.Single(await service.ScanAllAsync()).AssociatedAccountIds);
    }

    [Fact]
    public async Task ScanMappingDoesNotProveOwnership()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        await storage.SaveAsync(new AppState { Accounts = Profiles(), GameAccountMappings = new() { ["epic-a"] = "a" } });
        await using var provider = Create(directory.RootPath, new RecordingSwapper([]));
        Assert.Empty(Assert.Single(await provider.GetRequiredService<GameScannerService>().ScanAllAsync()).AssociatedAccountIds);
    }

    [Fact]
    public async Task ScanDoesNotCallAccountSwapperDiscovery()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        await storage.SaveAsync(new AppState { Accounts = Profiles() });
        var swapper = new RecordingSwapper([], true);
        await using var provider = Create(directory.RootPath, swapper);
        await provider.GetRequiredService<GameScannerService>().ScanAllAsync();
        Assert.Equal(0, swapper.Calls);
    }

    [Fact]
    public async Task EmptyPassiveReadDoesNotScan()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(directory.RootPath);
        await storage.SaveAsync(new AppState());
        var scanner = new FakeScanner();
        await using var provider = Create(directory.RootPath, new RecordingSwapper([], true), scanner);
        var service = provider.GetRequiredService<GameScannerService>();
        Assert.Empty(await service.GetGamesAsync());
        Assert.Equal(0, scanner.Calls);
    }

    [Fact]
    public async Task ScanOnlyNeverSyncsOrCaptures()
    {
        using var directory = new TemporaryDirectory();
        await new JsonStorageService(directory.RootPath).SaveAsync(new AppState { Accounts = Profiles() });
        var path = Path.Combine(directory.RootPath, "state.json");
        var bytes = await File.ReadAllBytesAsync(path);
        var swapper = new RecordingSwapper([], true);
        await using var provider = Create(directory.RootPath, swapper);
        var service = provider.GetRequiredService<GameScannerService>();
        Assert.Single(await service.ScanAllAsync());
        Assert.Single(await service.GetGamesAsync());
        Assert.Equal(0, swapper.Calls);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(path));
    }

    [Fact]
    public async Task FailedLocalScanRetainsOnlineLibrary()
    {
        await using var fixture = await LocalLibraryDiscoveryTests.Fixture.Create(
            PenguinLauncher.Models.Library.InstallationStatus.Unknown, LocalScanStates.Error);
        fixture.Scanner.Throw = true;
        var service = new GameScannerService(fixture.Discovery, fixture.Store, fixture.Migration, new(), fixture.Catalog);
        var game = Assert.Single(await service.ScanAllAsync());
        Assert.Equal("epic-a", game.Id);
        Assert.Equal(["a"], game.AssociatedAccountIds);
        Assert.Equal(PenguinLauncher.Models.Library.InstallationStatus.Unknown, game.InstallationStatus);
        Assert.Equal(["a"], Assert.Single(await service.GetGamesAsync()).AssociatedAccountIds);
    }

    private static List<Account> Profiles() => [new("a", "A", Platform.Epic, "subject-a", true), new("b", "B", Platform.Epic, "subject-b", false)];
    private static ServiceProvider Create(string root, RecordingSwapper swapper, FakeScanner? scanner = null)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<ILegacyStateReader>(new LegacyStateReader(Path.Combine(root, "state.json")));
        services.AddSingleton<ILibrarySnapshotStore>(_ => new LibrarySnapshotStore(Path.Combine(root, "library"), new LibraryFileSystem(), TimeProvider.System));
        services.AddSingleton<IInstallationProbe>(new LocalLibraryDiscoveryTests.FixedProbe(PenguinLauncher.Models.Library.InstallationStatus.Installed));
        services.AddSingleton<IGameScanner>(scanner ?? new FakeScanner());
        services.AddSingleton<IAccountSwapper>(swapper);
        services.AddLibraryServices();
        services.AddSingleton<GameScannerService>();
        return services.BuildServiceProvider();
    }

    private sealed class FakeScanner : IGameScanner
    {
        public int Calls { get; private set; }
        public Platform Platform => Platform.Epic;
        public bool IsInstalled() => true;
        public Task<List<Game>> ScanAsync() { Calls++; return Task.FromResult(new List<Game> { new("epic-a", "A game", Platform, "synthetic-install", "synthetic://launch", null, null, []) }); }
    }

    private sealed class RecordingSwapper(List<Account> accounts, bool reject = false) : IAccountSwapper
    {
        public Platform Platform => Platform.Epic;
        public int Calls { get; private set; }
        public Task<List<Account>> GetAvailableAccountsAsync()
        {
            Calls++;
            if (reject) throw new InvalidOperationException("Synthetic forbidden discovery");
            return Task.FromResult(accounts);
        }
        private Exception Forbidden() { Calls++; return new InvalidOperationException("Synthetic forbidden account operation"); }
        public Task<bool> SwapToAccountAsync(Account account) => throw Forbidden();
        public Task<Account?> GetActiveAccountAsync() => throw Forbidden();
        public Task BackupCurrentSessionAsync(string accountId) => throw Forbidden();
        public Task<bool> AddAccountAsync(Account account) => throw Forbidden();
        public Task<bool> RemoveAccountAsync(string accountId) => throw Forbidden();
        public Task<Account?> CaptureActiveSessionAsync(string? customDisplayName = null) => throw Forbidden();
        public Task<bool> LogoutAsync() => throw Forbidden();
    }
}
