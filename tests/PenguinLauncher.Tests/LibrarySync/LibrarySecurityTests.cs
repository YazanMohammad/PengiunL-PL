using Microsoft.AspNetCore.DataProtection;
using PenguinLauncher.Models;
using PenguinLauncher.Services.LibrarySync;
using PenguinLauncher.Tests.Fixtures;
using Xunit;

namespace PenguinLauncher.Tests.LibrarySync;

public class LibrarySecurityTests
{
    [Fact]
    public async Task EpicAcceptsOptionalTerminalCursorExactlyAsUpstreamProtocol()
    {
        using var handler = new LibraryHttpFixture("""{"account_id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
            """{"records":[],"responseMetadata":{}}""");
        using var http = new HttpClient(handler);
        var result = await new EpicLibraryClient(http).FetchLibraryAsync(new(Platform.Epic, PlatformLibraryClientTests.EpicId, "synthetic-access"));
        Assert.Empty(result.Games);
    }

    [Fact]
    public async Task EaKeepsExplicitlyEntitledAssociationWithoutCallingItAPurchase()
    {
        using var handler = new LibraryHttpFixture(
            """{"data":{"me":{"id":"1234","ownedGameProducts":{"next":null,"items":[{"originOfferId":"entitled-offer","status":"ACTIVE","product":{"name":"Synthetic entitlement","gamePlatformDetails":{"gamePlatform":"PC"},"gameProductUser":{"status":"ACTIVE","ownershipMethods":["ASSOCIATION"]}}}]}}}}""",
            """{"data":{"legacyOffers":[]}}""");
        using var http = new HttpClient(handler);
        var result = await new EaLibraryClient(http).FetchLibraryAsync(new(Platform.EA, "1234", "synthetic-token"));
        Assert.Equal("Entitled", Assert.Single(result.Games).AccessKind);
        Assert.Contains("ASSOCIATION", Uri.UnescapeDataString(handler.Requests[0].Uri.Query));
    }

    [Theory]
    [InlineData("{\"response\":{}}")]
    [InlineData("{\"response\":{\"game_count\":2,\"games\":[{\"appid\":100,\"name\":\"Synthetic\"}]}}")]
    [InlineData("{\"response\":{\"game_count\":1,\"games\":[{\"appid\":0,\"name\":\"Synthetic\"}]}}")]
    [InlineData("{\"response\":{\"game_count\":1,\"games\":[{\"appid\":100}]}}")]
    [InlineData("{\"response\":{\"game_count\":2,\"games\":[{\"appid\":100,\"name\":\"Synthetic\"},{\"appid\":100,\"name\":\"Synthetic\"}]}}")]
    [InlineData("synthetic-secret-not-json")]
    public async Task SteamNeverTreatsPrivateIncompleteOrMalformedInventoryAsEmpty(string json)
    {
        using var handler = new LibraryHttpFixture(json);
        using var http = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<LibrarySyncException>(() => new SteamLibraryClient(http).FetchLibraryAsync(new(Platform.Steam, PlatformLibraryClientTests.SteamId, new string('a', 32))));
        Assert.DoesNotContain("synthetic-secret", error.Message);
    }

    [Theory]
    [InlineData("{\"response\":{\"game_count\":0}}", 0)]
    [InlineData("{\"response\":{\"game_count\":0,\"games\":[]}}", 0)]
    public async Task SteamAcceptsExplicitZero(string json, int count)
    {
        using var handler = new LibraryHttpFixture(json);
        using var http = new HttpClient(handler);
        var result = await new SteamLibraryClient(http).FetchLibraryAsync(new(Platform.Steam, PlatformLibraryClientTests.SteamId, new string('a', 32)));
        Assert.Equal(count, result.Games.Count);
    }

    [Theory]
    [InlineData("76561198000000001 ", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("076561198000000001", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("1234", "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa")]
    [InlineData("76561198000000001", "not-a-real-key")]
    public async Task SteamRejectsMalformedIdentifiersBeforeSendingAnything(string id, string key)
    {
        using var handler = new LibraryHttpFixture();
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<LibrarySyncException>(() => new SteamLibraryClient(http).LinkAsync(id, key));
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task EpicRejectsOtherAccountsAuthorizationBeforeAnyLibraryRead()
    {
        using var handler = new LibraryHttpFixture("""{"account_id":"bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb","access_token":"synthetic-private"}""");
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<LibrarySyncException>(() => new EpicLibraryClient(http).LinkAsync(PlatformLibraryClientTests.EpicId, "synthetic-code"));
        var request = Assert.Single(handler.Requests);
        Assert.Contains("grant_type=authorization_code", request.Body);
        Assert.Contains("code=synthetic-code", request.Body);
        Assert.DoesNotContain("synthetic-code", request.Uri.ToString());
    }

    [Fact]
    public async Task EpicDetectsRepeatedPaginationCursor()
    {
        using var handler = new LibraryHttpFixture("""{"account_id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
            """{"records":[],"responseMetadata":{"nextCursor":"loop"}}""",
            """{"records":[],"responseMetadata":{"nextCursor":"loop"}}""");
        using var http = new HttpClient(handler);
        await Assert.ThrowsAsync<LibrarySyncException>(() => new EpicLibraryClient(http).FetchLibraryAsync(new(Platform.Epic, PlatformLibraryClientTests.EpicId, "synthetic-access")));
        Assert.Equal(3, handler.Requests.Count);
    }

    [Fact]
    public async Task EpicRefreshesExpiredAuthorizationAndVerifiesItsIdentity()
    {
        using var handler = new LibraryHttpFixture(
            """{"account_id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","access_token":"new-synthetic-access","refresh_token":"new-synthetic-refresh","expires_in":3600}""",
            """{"account_id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
            """{"records":[],"responseMetadata":{"nextCursor":null}}""");
        using var http = new HttpClient(handler);
        var result = await new EpicLibraryClient(http).FetchLibraryAsync(new(Platform.Epic, PlatformLibraryClientTests.EpicId, "old-synthetic-access", "synthetic-refresh", DateTimeOffset.UtcNow.AddHours(-1)));
        Assert.Equal("new-synthetic-access", result.Credential.AccessToken);
        Assert.Contains("grant_type=refresh_token", handler.Requests[0].Body);
        Assert.Equal("Bearer new-synthetic-access", handler.Requests[1].Authorization);
    }

    [Theory]
    [InlineData("{\"data\":{\"me\":{\"id\":\"5678\",\"ownedGameProducts\":{\"items\":[],\"next\":null}}}}")]
    [InlineData("{\"data\":{\"me\":{\"id\":\"1234\",\"ownedGameProducts\":{\"next\":null}}}}")]
    [InlineData("{\"errors\":[{\"message\":\"synthetic-private\"}]}")]
    public async Task EaRejectsIdentityMismatchAndUnavailableInventories(string body)
    {
        using var handler = new LibraryHttpFixture(body);
        using var http = new HttpClient(handler);
        var error = await Assert.ThrowsAsync<LibrarySyncException>(() => new EaLibraryClient(http).FetchLibraryAsync(new(Platform.EA, "1234", "synthetic-ea-token")));
        Assert.DoesNotContain("synthetic-private", error.Message);
    }

    [Fact]
    public async Task ProtectedBundleCannotBeCopiedToAnotherProfile()
    {
        using var directory = new TemporaryDirectory();
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), directory.RootPath);
        await Save(store, "alice");
        var alice = Directory.GetFiles(directory.RootPath).Single();
        await Save(store, "bob");
        var bob = Directory.GetFiles(directory.RootPath).Single(file => file != alice);
        File.Copy(alice, bob, overwrite: true);
        await Assert.ThrowsAsync<LibrarySyncException>(() => store.ReadAsync("bob"));
    }

    [Fact]
    public async Task FailedCancelledWritePreservesLastSuccessfulProtectedBundle()
    {
        using var directory = new TemporaryDirectory();
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), directory.RootPath);
        await Save(store, "alice");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Save(store, "alice", cancellation.Token));
        Assert.NotNull(await store.ReadAsync("alice"));
        Assert.Single(Directory.GetFiles(directory.RootPath));
    }

    [Fact]
    public async Task MismatchedPlatformIdentityCannotBeSaved()
    {
        using var directory = new TemporaryDirectory();
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), directory.RootPath);
        await Assert.ThrowsAsync<LibrarySyncException>(() => store.SaveAsync("alice", new(Platform.Steam, "user-a", "synthetic"),
            new("alice", Platform.Steam, "user-b", DateTimeOffset.UtcNow, [])));
        Assert.Empty(Directory.GetFiles(directory.RootPath));
    }

    [Fact]
    public async Task UnlinkWithoutExistingDirectoryIsIdempotent()
    {
        using var directory = new TemporaryDirectory();
        var store = new LibraryStore(new EphemeralDataProtectionProvider(), Path.Combine(directory.RootPath, "missing"));
        await store.DeleteAsync("alice");
        Assert.False(Directory.Exists(Path.Combine(directory.RootPath, "missing")));
    }

    [Fact]
    public void CredentialDiagnosticsDoNotExposeTokens()
    {
        var credential = new LibraryCredential(Platform.Epic, "synthetic-user", "synthetic-private-access", "synthetic-private-refresh");
        Assert.DoesNotContain(credential.AccessToken, credential.ToString());
        Assert.DoesNotContain(credential.RefreshToken!, credential.ToString());
    }

    private static Task Save(LibraryStore store, string account, CancellationToken cancellationToken = default) =>
        store.SaveAsync(account, new(Platform.Steam, "synthetic-user", "synthetic-private"), new(account, Platform.Steam, "synthetic-user", DateTimeOffset.UtcNow, [new("100", "Synthetic title")]), cancellationToken);
}
