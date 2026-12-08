using System.Net;
using System.Text;
using PenguinLauncher.Models;
using PenguinLauncher.Services.LibrarySync;
using Xunit;

namespace PenguinLauncher.Tests.LibrarySync;

public sealed class LibraryHttpFixture(params string[] responses) : HttpMessageHandler
{
    private readonly Queue<string> queue = new(responses);
    public List<(Uri Uri, string? Authorization, string Body)> Requests { get; } = [];
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Requests.Add((request.RequestUri!, request.Headers.Authorization?.ToString(),
            request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken)));
        Assert.NotEmpty(queue);
        return new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(queue.Dequeue(), Encoding.UTF8, "application/json") };
    }
}

public class PlatformLibraryClientTests
{
    internal const string SteamId = "76561198000000001";
    internal const string EpicId = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    private static IPlatformLibraryClient Client(string name, HttpClient http)
    {
        return name switch
        {
            "SteamLibraryClient" => new SteamLibraryClient(http),
            "EpicLibraryClient" => new EpicLibraryClient(http),
            "EaLibraryClient" => new EaLibraryClient(http),
            _ => throw new ArgumentException("Unknown synthetic provider")
        };
    }

    [Fact]
    public async Task EaVerifiesEveryPageAndPreservesSubscriptionAccessKind()
    {
        using var handler = new LibraryHttpFixture(
            """{"data":{"me":{"id":"1234","ownedGameProducts":{"next":"2","totalCount":2,"items":[{"originOfferId":"offer-a","status":"ACTIVE","product":{"name":"Synthetic purchased game","gamePlatformDetails":{"gamePlatform":"PC"},"gameProductUser":{"ownershipMethods":["PURCHASE"],"status":"ACTIVE"}}}]}}}}""",
            """{"data":{"me":{"id":"1234","ownedGameProducts":{"next":null,"totalCount":2,"items":[{"originOfferId":"offer-b","status":"ACTIVE","product":{"name":"Synthetic subscription game","gamePlatformDetails":{"gamePlatform":"PC"},"gameProductUser":{"ownershipMethods":["VAULT"],"status":"ACTIVE"}}}]}}}}""",
            """{"data":{"legacyOffers":[{"offerId":"offer-a","contentId":"100"},{"offerId":"offer-b","contentId":"200"}]}}""");
        using var http = new HttpClient(handler);
        var result = await Client("EaLibraryClient", http).FetchLibraryAsync(new LibraryCredential(Platform.EA, "1234", "synthetic-ea-access"));
        Assert.Equal(2, result.Games.Count);
        Assert.Equal("Owned", result.Games[0].AccessKind);
        Assert.Equal("Subscription", result.Games[1].AccessKind);
        Assert.Equal(["100"], result.Games[0].AlternateIds);
        Assert.All(handler.Requests, request => Assert.Equal("service-aggregation-layer.juno.ea.com", request.Uri.Host));
        Assert.Contains("getPreloadedOwnedGames", handler.Requests[0].Uri.Query);
        Assert.Contains("DIGITAL_FULL_GAME", Uri.UnescapeDataString(handler.Requests[0].Uri.Query));
    }

    [Fact]
    public async Task EpicVerifiesIdentityAndFollowsLibraryCursorWithCatalogIds()
    {
        using var handler = new LibraryHttpFixture(
            """{"account_id":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"}""",
            """{"records":[{"appName":"actual-app","namespace":"game-ns","catalogItemId":"catalog-1"}],"responseMetadata":{"nextCursor":"second"}}""",
            """{"catalog-1":{"title":"Synthetic Epic title","categories":[{"path":"applications"}],"keyImages":[]}}""",
            """{"records":[],"responseMetadata":{"nextCursor":null}}""");
        using var http = new HttpClient(handler);
        var client = Client("EpicLibraryClient", http);
        var result = await client.FetchLibraryAsync(new LibraryCredential(Platform.Epic, EpicId, "synthetic-access"));
        var game = Assert.Single(result.Games);
        Assert.Equal("actual-app", game.PlatformGameId);
        Assert.Equal("game-ns", game.CatalogNamespace);
        Assert.Equal("catalog-1", game.CatalogItemId);
        Assert.Contains("cursor=second", handler.Requests.Last().Uri.Query);
        Assert.All(handler.Requests, request => Assert.Equal("Bearer synthetic-access", request.Authorization));
    }

    [Fact]
    public async Task SteamReadsOnlySpecifiedUsersCompleteOwnedLibrary()
    {
        using var handler = new LibraryHttpFixture("""{"response":{"game_count":1,"games":[{"appid":100,"name":"Synthetic title"}]}}""");
        using var http = new HttpClient(handler);
        var client = Client("SteamLibraryClient", http);
        var credential = new LibraryCredential(Platform.Steam, SteamId, new string('a', 32));
        var result = await client.FetchLibraryAsync(credential);
        var game = Assert.Single(result.Games);
        Assert.Equal("100", game.PlatformGameId);
        Assert.Equal("Synthetic title", game.Name);
        Assert.Equal("steam://rungameid/100", game.LaunchUri);
        var request = Assert.Single(handler.Requests);
        Assert.Equal("api.steampowered.com", request.Uri.Host);
        Assert.Contains("steamid=" + SteamId, request.Uri.Query);
        Assert.Contains("include_appinfo=true", request.Uri.Query);
        Assert.Contains("include_played_free_games=true", request.Uri.Query);
    }
}
