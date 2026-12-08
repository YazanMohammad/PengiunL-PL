using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using PenguinLauncher.Hosting;
using PenguinLauncher.Endpoints;
using PenguinLauncher.Models;
using PenguinLauncher.Services.AccountSwapper;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Services.LibrarySync;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.LibrarySync;

public class LibraryIntegrationTests
{
    [Fact]
    public async Task ProductionDependencyRegistrationResolvesWithIsolatedProtectedStore()
    {
        using var directory = new TemporaryDirectory();
        var services = new ServiceCollection();
        services.AddSingleton(new JsonStorageService(Path.Combine(directory.RootPath, "state")));
        services.AddPenguinLibrarySync();
        services.AddSingleton(new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected")));
        await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
        Assert.Equal(3, provider.GetServices<IPlatformLibraryClient>().Count());
        Assert.Empty(await provider.GetRequiredService<LibrarySyncService>().GetStatusesAsync());
    }

    [Fact]
    public async Task UnauthorizedLibraryRoutesNeverResolveSensitiveServices()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var resolutions = 0;
        builder.Services.AddSingleton<LibrarySyncService>(_ =>
        {
            resolutions++;
            throw new InvalidOperationException("A protected service must not resolve before authentication.");
        });
        await using var app = builder.Build();
        app.UseLocalApiBoundary(ApiSessionPolicy.Create(true, false, new string('A', 43), null));
        app.MapLibraryEndpoints();
        await app.StartAsync();
        using var http = app.GetTestClient();
        http.BaseAddress = new Uri("http://localhost:5100");
        foreach (var pair in new[] { (HttpMethod.Get, "/api/libraries/status"), (HttpMethod.Get, "/api/libraries/a/link-info"),
            (HttpMethod.Post, "/api/libraries/a/link"), (HttpMethod.Post, "/api/libraries/a/sync"), (HttpMethod.Delete, "/api/libraries/a/link") })
        {
            using var request = new HttpRequestMessage(pair.Item1, pair.Item2);
            using var response = await http.SendAsync(request);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
        Assert.Equal(0, resolutions);
    }

    [Fact]
    public async Task CachedGameReadsOverlayLinkedLibraryWithoutScanningVendorFiles()
    {
        using var directory = new TemporaryDirectory();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var owner = new Account("steam_a", "Alice", Platform.Steam, "synthetic-a", false);
        await storage.SaveAsync(new AppState { Accounts = [owner], Games = [new("installed", "Local", Platform.Steam, "", null, null, null, [])], LibraryOwnershipVersion = GameScannerService.CurrentLibraryOwnershipVersion });
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected"));
        await store.SaveAsync(owner.Id, new(Platform.Steam, owner.PlatformUserId, "synthetic"), new(owner.Id, owner.Platform, owner.PlatformUserId, DateTimeOffset.UtcNow, [new("100", "Remote title")]));
        var libraries = new LibrarySyncService(storage, store, []);

        var accounts = new AccountSwapperService([], NullLogger<AccountSwapperService>.Instance);
        var scanner = new GameScannerService([], accounts, storage, NullLogger<GameScannerService>.Instance, libraries);
        var result = await scanner.GetGamesAsync();
        Assert.Equal([owner.Id], result.Single(game => game.PlatformGameId == "100").AssociatedAccountIds);
        Assert.Equal(2, result.Count);
        Assert.Single((await storage.LoadAsync()).Games);
    }

    [Fact]
    public async Task RealLibraryRoutesLinkAndReturnOnlyPublicStatus()
    {
        using var directory = new TemporaryDirectory();
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        builder.Logging.ClearProviders();
        var storage = new JsonStorageService(Path.Combine(directory.RootPath, "state"));
        var account = new Account("steam_a", "Alice", Platform.Steam, "synthetic-a", false);
        await storage.SaveAsync(new AppState { Accounts = [account] });
        var platform = new FixtureLibraryClient();
        platform.Libraries[account.PlatformUserId] = [new("100", "Synthetic game")];
        builder.Services.AddSingleton(new LibrarySyncService(storage,
            new(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "protected")), [platform]));
        await using var app = builder.Build();
        app.MapLibraryEndpoints();
        await app.StartAsync();
        using var http = app.GetTestClient();
        using var response = await http.PostAsJsonAsync("/api/libraries/steam_a/link", new { credential = "synthetic-private-key" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("synthetic-private-key", text);
        Assert.Contains("gameCount", text);
        using var status = await http.GetAsync("/api/libraries/status");
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);
        Assert.DoesNotContain("synthetic-private-key", await status.Content.ReadAsStringAsync());
    }
}
