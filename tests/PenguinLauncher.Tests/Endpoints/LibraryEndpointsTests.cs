using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.Endpoints;

public class LibraryEndpointsTests
{
    [Fact]
    public async Task MissingLocalTokenRejectsBeforeHandler()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        f.Client.DefaultRequestHeaders.Authorization = null;
        foreach (var route in new[] { "/api/library/status", "/api/library/accounts", "/api/library/operations/unknown", "/api/games/" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await f.Client.GetAsync(route)).StatusCode);
        foreach (var route in new[] { "/api/library/accounts/a/sync", "/api/library/accounts/a/disconnect", "/api/games/scan" })
            Assert.Equal(HttpStatusCode.Unauthorized, (await f.Client.PostAsync(route, null)).StatusCode);
        Assert.Empty(f.Provider.Calls);
        Assert.Equal(0, f.Scanner.Calls);
        Assert.Equal(0, f.Swapper.ForbiddenCalls);
    }

    [Theory]
    [InlineData("sync")]
    [InlineData("disconnect")]
    public async Task UnknownAccountIs404(string action)
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        await AssertError(await f.Client.PostAsync($"/api/library/accounts/unknown/{action}", null), HttpStatusCode.NotFound, "account_not_found");
    }

    [Fact]
    public async Task NoProviderIs409()
    {
        await using var f = await LibraryApiFixture.CreateAsync(providerAvailable: false);
        await AssertError(await f.Client.PostAsync("/api/library/accounts/a/sync", null), HttpStatusCode.Conflict, "provider_unavailable");
    }

    [Fact]
    public async Task UnconnectedAccountIs409()
    {
        await using var f = await LibraryApiFixture.CreateAsync(connected: false);
        await AssertError(await f.Client.PostAsync("/api/library/accounts/a/sync", null), HttpStatusCode.Conflict, "connection_required");
    }

    [Fact]
    public async Task SyncIs202WithReusableOperationId()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<LibraryPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Provider.Steps.Enqueue((_, _, ct) => { entered.SetResult(); return release.Task.WaitAsync(ct); });
        try
        {
            var first = await f.Client.PostAsync("/api/library/accounts/a/sync", null);
            Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
            var id = (await first.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString();
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var second = await f.Client.PostAsync("/api/library/accounts/a/sync", null);
            Assert.Equal(HttpStatusCode.Accepted, second.StatusCode);
            Assert.Equal(id, (await second.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString());
            Assert.Single(f.Provider.Calls);
            Assert.Equal(HttpStatusCode.OK, (await f.Client.GetAsync($"/api/library/operations/{id}")).StatusCode);
        }
        finally { release.TrySetResult(LibraryApiFixture.FinalPage); }
    }

    [Fact]
    public async Task UnknownOperationIs404()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        await AssertError(await f.Client.GetAsync("/api/library/operations/unknown"), HttpStatusCode.NotFound, "operation_not_found");
    }

    [Fact]
    public async Task StoredAccountsReadDoesNotCapture()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        var response = await f.Client.GetAsync("/api/library/accounts");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var account = Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal("a", account.GetProperty("id").GetString());
        Assert.Equal("subject", account.GetProperty("platformUserId").GetString());
        Assert.Equal(JsonValueKind.Null, account.GetProperty("sessionBackupPath").ValueKind);
        Assert.Equal(0, f.Swapper.ForbiddenCalls);
        Assert.Equal(f.LegacyBytes, await File.ReadAllBytesAsync(f.LegacyPath));
    }

    [Fact]
    public async Task ExistingGameEndpointsReturnArrayWithLegacyFields()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        var response = await f.Client.GetAsync("/api/games/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var game = Assert.Single((await response.Content.ReadFromJsonAsync<JsonElement>()).EnumerateArray());
        Assert.Equal("public-old", game.GetProperty("id").GetString());
        Assert.Equal("Synthetic title", game.GetProperty("name").GetString());
        Assert.Equal("Epic", game.GetProperty("platform").GetString());
        Assert.True(game.GetProperty("isInstalled").GetBoolean());
        Assert.Equal("synthetic://launch", game.GetProperty("launchUri").GetString());
        Assert.Equal("a", Assert.Single(game.GetProperty("associatedAccountIds").EnumerateArray()).GetString());
        Assert.Equal("Installed", game.GetProperty("installationStatus").GetString());
    }

    [Fact]
    public async Task RealGameReadDoesNotCallLegacyDiscoveryOrProvider()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        foreach (var route in new[] { "/api/library/status", "/api/library/accounts", "/api/games/" })
            Assert.Equal(HttpStatusCode.OK, (await f.Client.GetAsync(route)).StatusCode);
        Assert.Equal(0, f.Scanner.Calls);
        Assert.Empty(f.Provider.Calls);
        foreach (var route in new[] { "/api/games/?rescan=true", "/api/games/scan" })
        {
            var response = route.EndsWith("scan", StringComparison.Ordinal)
                ? await f.Client.PostAsync(route, null) : await f.Client.GetAsync(route);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Equal(2, f.Scanner.Calls);
        Assert.Empty(f.Provider.Calls);
        Assert.Equal(0, f.Swapper.ForbiddenCalls);
        Assert.Equal(0, f.Swapper.RemovalCalls);
        Assert.Equal(f.LegacyBytes, await File.ReadAllBytesAsync(f.LegacyPath));
    }

    [Fact]
    public async Task DisconnectExistingUnboundAccountIsIdempotent()
    {
        await using var f = await LibraryApiFixture.CreateAsync(connected: false);
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.OK, (await f.Client.PostAsync("/api/library/accounts/a/disconnect", null)).StatusCode);
        Assert.Empty(f.Provider.Calls);
    }

    [Fact]
    public async Task ProductionRegistrationContainsNoOnlineProvider()
    {
        var services = new ServiceCollection();
        services.AddLibraryServices();
        await using var provider = services.BuildServiceProvider();
        Assert.Empty(provider.GetServices<ILibraryProvider>());
        var coordinator = provider.GetRequiredService<LibrarySyncCoordinator>();
        Assert.Same(coordinator, Assert.Single(provider.GetServices<IHostedService>()));
        // Resolve only: never StartAsync or read production storage.
    }

    [Fact]
    public async Task ProviderFaultOperationAndDrainingResponseStaySafe()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var providerRelease = new TaskCompletionSource<LibraryPage>(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cleanupRelease = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        f.Provider.Steps.Enqueue((_, _, _) => { entered.SetResult(); return providerRelease.Task; });
        try
        {
            var response = await f.Client.PostAsync("/api/library/accounts/a/sync", null);
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            var id = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetString()!;
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            f.GatedStore.BeforeNextUpdate = async () => { cleanupEntered.SetResult(); await cleanupRelease.Task; };
            providerRelease.SetException(new InvalidOperationException("synthetic-secret-canary " + LibraryApiFixture.Token));
            await cleanupEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            await AssertError(await f.Client.PostAsync("/api/library/accounts/a/sync", null), HttpStatusCode.Conflict, "sync_draining");
            var operationResponse = await f.Client.GetAsync($"/api/library/operations/{id}");
            var operation = await operationResponse.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("failed", operation.GetProperty("state").GetString());
            Assert.Equal("sync_failed", operation.GetProperty("failureCode").GetString());
            var body = await operationResponse.Content.ReadAsStringAsync();
            Assert.DoesNotContain("synthetic-secret-canary", body);
            Assert.DoesNotContain(LibraryApiFixture.Token, body);
            Assert.Equal("no-store", operationResponse.Headers.CacheControl?.ToString());
            Assert.Contains("Origin", operationResponse.Headers.Vary);
            var statusResponse = await f.Client.GetAsync("/api/library/status");
            var status = await statusResponse.Content.ReadAsStringAsync();
            Assert.Contains("refresh_failed", status);
            Assert.Contains("sync_failed", status);
            Assert.DoesNotContain("synthetic-secret-canary", status);
            Assert.Single(f.Provider.Calls);
            Assert.Equal(0, f.Scanner.Calls);
            Assert.Equal(0, f.Swapper.ForbiddenCalls);
        }
        finally { providerRelease.TrySetResult(LibraryApiFixture.FinalPage); cleanupRelease.TrySetResult(); }
    }

    [Fact]
    public async Task StoppedCoordinatorIsSafe409()
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        await f.Coordinator.StopAsync(default);
        await AssertError(await f.Client.PostAsync("/api/library/accounts/a/sync", null), HttpStatusCode.Conflict, "coordinator_stopped");
        Assert.Empty(f.Provider.Calls);
    }

    [Theory]
    [InlineData("/api/library/status")]
    [InlineData("/api/library/accounts/a/sync")]
    [InlineData("/api/library/accounts/a/disconnect")]
    [InlineData("/api/games/")]
    [InlineData("/api/games/?rescan=true")]
    [InlineData("/api/games/scan")]
    public async Task CorruptSnapshotsFailSafely(string route)
    {
        await using var f = await LibraryApiFixture.CreateAsync();
        foreach (var file in new[] { "library-v1.json", "library-v1.backup.json" })
            await File.WriteAllTextAsync(Path.Combine(f.Directory.RootPath, "library", file), "synthetic-secret-canary " + LibraryApiFixture.Token);
        var response = route.EndsWith("sync", StringComparison.Ordinal) || route.EndsWith("disconnect", StringComparison.Ordinal) || route.EndsWith("scan", StringComparison.Ordinal)
            ? await f.Client.PostAsync(route, null) : await f.Client.GetAsync(route);
        await AssertError(response, HttpStatusCode.InternalServerError, "library_storage_failed");
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("synthetic-secret-canary", body);
        Assert.DoesNotContain(LibraryApiFixture.Token, body);
        Assert.Empty(f.Provider.Calls);
        Assert.Equal(0, f.Scanner.Calls);
        Assert.Equal(0, f.Swapper.ForbiddenCalls);
    }

    internal static async Task AssertError(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        Assert.Equal(status, response.StatusCode);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains("Origin", response.Headers.Vary);
        Assert.Equal(code, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString());
    }
}
