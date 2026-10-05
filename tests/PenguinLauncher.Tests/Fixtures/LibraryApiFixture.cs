using System.Net.Http.Headers;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PenguinLauncher.Endpoints;
using PenguinLauncher.Hosting;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.AccountSwapper;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Services.Storage;

namespace PenguinLauncher.Tests.Fixtures;

// Actual routes and boundary; all filesystem and vendor boundaries are synthetic.
public sealed class LibraryApiFixture : IAsyncDisposable
{
    public const string Token = "AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private readonly WebApplication app;
    public TemporaryDirectory Directory { get; }
    public HttpClient Client { get; }
    public LibrarySnapshotStore Store { get; }
    public GatedLibraryStore GatedStore { get; }
    public LibrarySyncCoordinator Coordinator { get; }
    public ScriptedLibraryProvider Provider { get; }
    public CountingLocalScanner Scanner { get; }
    public DeletionAccountSwapper Swapper { get; }
    public byte[] LegacyBytes { get; }
    public string LegacyPath => Path.Combine(Directory.RootPath, "state.json");
    public static LibraryGame CachedGame => new(new(Platform.Epic, "old"), "public-old", "Synthetic title", null, null, "synthetic://launch", false);
    public static LibraryPage FinalPage => new("subject", [new(new(Platform.Epic, "new"), "public-new", "New synthetic title", null, null, null, false)], null, true, "new-revision", 50);

    private LibraryApiFixture(WebApplication app, TemporaryDirectory directory, HttpClient client,
        LibrarySnapshotStore store, GatedLibraryStore gated, ScriptedLibraryProvider provider,
        CountingLocalScanner scanner, DeletionAccountSwapper swapper, byte[] legacyBytes)
    {
        this.app = app;
        Directory = directory;
        Client = client;
        Store = store;
        GatedStore = gated;
        Provider = provider;
        Scanner = scanner;
        Swapper = swapper;
        LegacyBytes = legacyBytes;
        Coordinator = app.Services.GetRequiredService<LibrarySyncCoordinator>();
    }

    public static async Task<LibraryApiFixture> CreateAsync(bool providerAvailable = true, bool connected = true)
    {
        var directory = new TemporaryDirectory();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = [], ContentRootPath = AppContext.BaseDirectory });
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        var storage = new JsonStorageService(directory.RootPath);
        await storage.SaveAsync(new AppState
        {
            Accounts = [new("a", "Synthetic", Platform.Epic, "subject", false) { SessionBackupPath = "synthetic-secret-backup", LastLogin = new(2026, 1, 1) }]
        });
        var legacyBytes = await File.ReadAllBytesAsync(Path.Combine(directory.RootPath, "state.json"));
        var clock = new ManualLibraryTimeProvider();
        var store = new LibrarySnapshotStore(Path.Combine(directory.RootPath, "library"), new LibraryFileSystem(), clock);
        await store.UpdateAsync((d, _) => ValueTask.FromResult(d with
        {
            LegacyMigrationComplete = true,
            Games = [CachedGame],
            Bindings = connected ? [new("binding-a", "a", Platform.Epic, "synthetic", "subject", 0, BindingState.Connected),
                new("binding-other", "a", Platform.Epic, "other", "other-subject", 4, BindingState.Connected)] : [],
            Memberships = connected ? [new(CachedGame.Key, "a", "binding-a", "subject", MembershipEvidence.AuthenticatedLibrary, clock.GetUtcNow(), "old-revision")] : [],
            Installations = [new(CachedGame.Key, Path.Combine(directory.RootPath, "install"), InstallationStatus.Installed, clock.GetUtcNow(), false)]
        }), default);
        var gated = new GatedLibraryStore(store);
        var provider = new ScriptedLibraryProvider();
        var scanner = new CountingLocalScanner();
        var swapper = new DeletionAccountSwapper();
        builder.Services.AddSingleton<TimeProvider>(clock);
        builder.Services.AddSingleton<ILegacyStateReader>(new LegacyStateReader(Path.Combine(directory.RootPath, "state.json")));
        builder.Services.AddSingleton<ILibrarySnapshotStore>(gated);
        builder.Services.AddSingleton<IInstallationProbe>(new SyntheticInstallationProbe());
        builder.Services.AddSingleton<IGameScanner>(scanner);
        if (providerAvailable) builder.Services.AddSingleton<ILibraryProvider>(provider);
        builder.Services.AddLibraryServices();
        builder.Services.AddSingleton<GameScannerService>();
        builder.Services.AddSingleton(storage);
        builder.Services.AddSingleton(new AccountSwapperService([swapper], Microsoft.Extensions.Logging.Abstractions.NullLogger<AccountSwapperService>.Instance));
        var app = builder.Build();
        app.UseLocalApiBoundary(ApiSessionPolicy.Create(true, true, Token, "http://localhost:5173"));
        app.UseExceptionHandler(errors => errors.Run(async context =>
        {
            context.Response.StatusCode = 500;
            var error = context.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>()?.Error;
            await context.Response.WriteAsJsonAsync(new { error = error?.Message });
        }));
        app.MapLibraryEndpoints();
        app.MapGameEndpoints();
        app.MapAccountEndpoints();
        app.MapFallback("/api/{**path}", LocalApiBoundary.WriteApiNotFoundAsync);
        try
        {
            await app.StartAsync();
            var client = app.GetTestClient();
            client.BaseAddress = new("http://localhost:5100");
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", Token);
            client.DefaultRequestHeaders.Add("Origin", "http://localhost:5173");
            return new(app, directory, client, store, gated, provider, scanner, swapper, legacyBytes);
        }
        catch
        {
            await app.DisposeAsync();
            await store.DisposeAsync();
            directory.Dispose();
            throw;
        }
    }

    public async Task<LibraryOperation> FinishedAsync(string id)
    {
        using var watchdog = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (Coordinator.GetOperation(id)?.FinishedAt is null)
        {
            watchdog.Token.ThrowIfCancellationRequested();
            await Task.Yield();
        }
        return Coordinator.GetOperation(id)!;
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await Coordinator.DisposeAsync();
        await app.DisposeAsync();
        await Store.DisposeAsync();
        Directory.Dispose();
    }

    public sealed class CountingLocalScanner : IGameScanner
    {
        public Platform Platform => Platform.Epic;
        public int Calls { get; private set; }
        public bool IsInstalled() => true;
        public Task<List<Game>> ScanAsync() { Calls++; return Task.FromResult(new List<Game>()); }
    }

    private sealed class SyntheticInstallationProbe : IInstallationProbe
    {
        public Task<InstallationStatus> CheckAsync(string path, CancellationToken cancellationToken) => Task.FromResult(InstallationStatus.Installed);
    }

    public sealed class DeletionAccountSwapper : IAccountSwapper
    {
        public Platform Platform => Platform.Epic;
        public int ForbiddenCalls { get; private set; }
        public int RemovalCalls { get; private set; }
        public Func<string, Task<bool>>? Remove { get; set; }
        public Task<bool> RemoveAccountAsync(string accountId)
        {
            RemovalCalls++;
            return Remove is not null ? Remove(accountId) : Reject<bool>();
        }
        public Task<bool> SwapToAccountAsync(Account account) => Reject<bool>();
        public Task<Account?> GetActiveAccountAsync() => Reject<Account?>();
        public Task<List<Account>> GetAvailableAccountsAsync() => Reject<List<Account>>();
        public Task BackupCurrentSessionAsync(string accountId) => Reject<bool>();
        public Task<bool> AddAccountAsync(Account account) => Reject<bool>();
        public Task<Account?> CaptureActiveSessionAsync(string? customDisplayName = null) => Reject<Account?>();
        public Task<bool> LogoutAsync() => Reject<bool>();
        private Task<T> Reject<T>() { ForbiddenCalls++; throw new InvalidOperationException("Forbidden synthetic vendor operation."); }
    }
}
