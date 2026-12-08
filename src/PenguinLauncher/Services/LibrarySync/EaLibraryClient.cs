using System.Text.Json;
using System.Text.RegularExpressions;
using PenguinLauncher.Models;

namespace PenguinLauncher.Services.LibrarySync;

public sealed class EaLibraryClient(HttpClient http) : IPlatformLibraryClient
{
    private const string GraphQl = "https://service-aggregation-layer.juno.ea.com/graphql";
    private const string QueryHash = "779f1cd1355699752e20c0b3877847f4e3010ef5de131c248e98f8eff84f0718";
    private static readonly string[] OwnedMethods = ["PURCHASE", "REDEMPTION", "GIFT_RECEIPT", "ENTITLEMENT_GRANT", "DIRECT_ENTITLEMENT", "PRE_ORDER_PURCHASE", "STEAM", "EPIC"];
    private static readonly string[] SubscriptionMethods = ["VAULT", "XGP_VAULT", "STEAM_VAULT", "STEAM_SUBSCRIPTION", "EPIC_VAULT", "EPIC_SUBSCRIPTION"];
    public Platform Platform => Platform.EA;

    public LibraryLinkInfo GetLinkInfo() => new("https://www.ea.com/login", "EA website access token",
        "Advanced linking: sign in on EA's website, visit its deals page, and use your browser's Network developer tools to copy only the " +
        "Bearer token from a request to service-aggregation-layer.juno.ea.com/graphql. Paste the token without 'Bearer ' here, not in chat. " +
        "This profile must use your numeric EA nucleus PID. This short-lived token cannot be renewed automatically; authorize again when it expires. " +
        "Never enter a password or cookie. This does not switch or sign out the EA app.");

    public async Task<LibraryCredential> LinkAsync(string platformUserId, string credential, CancellationToken cancellationToken = default)
    {
        var linked = new LibraryCredential(Platform, platformUserId, credential);
        Validate(linked);
        using var document = await ReadPageAsync(linked, "0", cancellationToken);
        VerifyMe(document.RootElement, linked.PlatformUserId);
        return linked;
    }

    private Task<JsonDocument> ReadPageAsync(LibraryCredential credential, string next, CancellationToken cancellationToken)
    {
        var variables = JsonSerializer.Serialize(new
        {
            isMac = false, addFieldsToPreloadGames = true, locale = "en", limit = 500, next,
            type = new[] { "DIGITAL_FULL_GAME", "PACKAGED_FULL_GAME" }, entitlementEnabled = true,
            storefronts = new[] { "EA", "STEAM", "EPIC" }, platforms = new[] { "PC" },
            ownershipMethods = OwnedMethods.Concat(SubscriptionMethods).Concat(["UNKNOWN", "ASSOCIATION"]).ToArray()
        });
        var extensions = JsonSerializer.Serialize(new { persistedQuery = new { version = 1, sha256Hash = QueryHash } });
        return LibraryHttp.SendAsync(http, LibraryHttp.Get(GraphQl + "?operationName=getPreloadedOwnedGames&variables=" +
            Uri.EscapeDataString(variables) + "&extensions=" + Uri.EscapeDataString(extensions), credential.AccessToken), cancellationToken);
    }

    private static JsonElement VerifyMe(JsonElement root, string expectedId)
    {
        var me = LibraryHttp.Required(LibraryHttp.Required(root, "data", JsonValueKind.Object), "me", JsonValueKind.Object);
        LibraryHttp.Match(LibraryHttp.Text(me, "id"), expectedId);
        return me;
    }

    public async Task<(LibraryCredential Credential, IReadOnlyList<LibraryEntry> Games)> FetchLibraryAsync(
        LibraryCredential credential, CancellationToken cancellationToken = default)
    {
        Validate(credential);
        var entries = new Dictionary<string, LibraryEntry>(StringComparer.OrdinalIgnoreCase);
        var cursors = new HashSet<string>(StringComparer.Ordinal) { "0" };
        string? next = "0";
        do
        {
            if (cursors.Count > 1000) throw new LibrarySyncException(LibraryHttp.Failure);
            using var document = await ReadPageAsync(credential, next, cancellationToken);
            var me = VerifyMe(document.RootElement, credential.PlatformUserId);
            var page = LibraryHttp.Required(me, "ownedGameProducts", JsonValueKind.Object);
            var items = LibraryHttp.Required(page, "items", JsonValueKind.Array);
            foreach (var item in items.EnumerateArray())
            {
                if (LibraryHttp.Text(item, "status") != "ACTIVE") continue;
                var product = LibraryHttp.Required(item, "product", JsonValueKind.Object);
                var platform = LibraryHttp.Text(LibraryHttp.Required(product, "gamePlatformDetails", JsonValueKind.Object), "gamePlatform");
                if (!platform.Split('_').Contains("PC", StringComparer.Ordinal)) continue;
                var user = LibraryHttp.Required(product, "gameProductUser", JsonValueKind.Object);
                if (LibraryHttp.Text(user, "status") != "ACTIVE") continue;
                var methods = LibraryHttp.Required(user, "ownershipMethods", JsonValueKind.Array).EnumerateArray()
                    .Select(method => method.ValueKind == JsonValueKind.String ? method.GetString()! : throw new LibrarySyncException(LibraryHttp.Failure)).ToArray();
                var access = methods.Intersect(OwnedMethods).Any() ? "Owned" : methods.Intersect(SubscriptionMethods).Any() ? "Subscription" :
                    methods.Intersect(["UNKNOWN", "ASSOCIATION"]).Any() ? "Entitled" : null;
                if (access is null) continue;
                var offer = LibraryHttp.Text(item, "originOfferId");
                entries[offer] = new LibraryEntry(offer, LibraryHttp.Text(product, "name"),
                    "origin://launchgame/" + Uri.EscapeDataString(offer), AccessKind: access);
            }
            if (!page.TryGetProperty("next", out _)) throw new LibrarySyncException(LibraryHttp.Failure);
            next = LibraryHttp.OptionalText(page, "next");
            if (next is not null && !cursors.Add(next)) throw new LibrarySyncException(LibraryHttp.Failure);
        } while (next is not null);
        foreach (var batch in entries.Keys.ToArray().Chunk(200))
        {
            const string query = "query getLegacyCatalogDefs($offerIds: [String!]!, $locale: Locale) { legacyOffers(offerIds: $offerIds, locale: $locale) { offerId: id contentId } }";
            var request = new HttpRequestMessage(HttpMethod.Post, GraphQl)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                { query, operationName = "getLegacyCatalogDefs", variables = new { locale = "DEFAULT", offerIds = batch } }),
                    System.Text.Encoding.UTF8, "application/json")
            };
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", credential.AccessToken);
            using var metadata = await LibraryHttp.SendAsync(http, request, cancellationToken);
            foreach (var offer in LibraryHttp.Required(LibraryHttp.Required(metadata.RootElement, "data", JsonValueKind.Object), "legacyOffers", JsonValueKind.Array).EnumerateArray())
            {
                var id = LibraryHttp.Text(offer, "offerId");
                if (entries.TryGetValue(id, out var entry) && LibraryHttp.OptionalText(offer, "contentId") is { } contentId)
                    entries[id] = entry with { AlternateIds = [contentId] };
            }
        }
        return (credential, entries.Values.ToArray());
    }

    private static void Validate(LibraryCredential credential)
    {
        if (credential.Platform != Platform.EA || !Regex.IsMatch(credential.PlatformUserId, "\\A[1-9][0-9]{0,19}\\z") ||
            string.IsNullOrWhiteSpace(credential.AccessToken) || credential.AccessToken.Length > 16384 || credential.AccessToken.Any(char.IsWhiteSpace))
            throw new LibrarySyncException("This profile requires its numeric EA nucleus PID and a valid EA website access token.");
    }
}
