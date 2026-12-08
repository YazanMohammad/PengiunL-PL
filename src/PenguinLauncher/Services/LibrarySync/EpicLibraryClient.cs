using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using PenguinLauncher.Models;

namespace PenguinLauncher.Services.LibrarySync;

public sealed class EpicLibraryClient(HttpClient http) : IPlatformLibraryClient
{
    // Published launcher OAuth client constants, not user credentials. Protocol provenance is documented in library-sync.md.
    private const string LauncherClientId = "34a02cf8f4414e29b15921876da36f9a";
    private const string LauncherClientKey = "daafbccc737745039dffe53d94fc76cf";
    private const string OAuth = "https://account-public-service-prod03.ol.epicgames.com/account/api/oauth/";
    public Platform Platform => Platform.Epic;

    public LibraryLinkInfo GetLinkInfo() => new(
        "https://www.epicgames.com/id/login?redirectUrl=" + Uri.EscapeDataString(
            "https://www.epicgames.com/id/api/redirect?clientId=" + LauncherClientId + "&responseType=code"),
        "Authorization code", "Sign in on Epic's website and paste only the short-lived authorizationCode into this app. " +
        "It must belong to this profile's Epic account ID. Never enter your password here. This links the library, not the launcher's active session.");

    public async Task<LibraryCredential> LinkAsync(string platformUserId, string credential, CancellationToken cancellationToken = default)
    {
        ValidateId(platformUserId);
        if (string.IsNullOrWhiteSpace(credential) || credential.Length > 4096) throw new LibrarySyncException(LibraryHttp.Failure);
        var result = await ExchangeAsync(platformUserId, "authorization_code", "code", credential, cancellationToken);
        await VerifyAsync(result, cancellationToken);
        return result;
    }

    private async Task<LibraryCredential> ExchangeAsync(string userId, string grant, string field, string value, CancellationToken cancellationToken)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, OAuth + "token")
        { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = grant, [field] = value, ["token_type"] = "eg1" }) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(LauncherClientId + ":" + LauncherClientKey)));
        using var document = await LibraryHttp.SendAsync(http, request, cancellationToken);
        var root = document.RootElement;
        LibraryHttp.Match(LibraryHttp.Text(root, "account_id"), userId);
        var expires = root.TryGetProperty("expires_in", out var seconds) && seconds.TryGetInt32(out var duration) && duration > 0
            ? DateTimeOffset.UtcNow.AddSeconds(Math.Min(duration, 86400 * 30)) : (DateTimeOffset?)null;
        return new LibraryCredential(Platform, userId, LibraryHttp.Text(root, "access_token"), LibraryHttp.OptionalText(root, "refresh_token"), expires);
    }

    private async Task VerifyAsync(LibraryCredential credential, CancellationToken cancellationToken)
    {
        using var document = await LibraryHttp.SendAsync(http, LibraryHttp.Get(OAuth + "verify", credential.AccessToken), cancellationToken);
        LibraryHttp.Match(LibraryHttp.Text(document.RootElement, "account_id"), credential.PlatformUserId);
    }

    public async Task<(LibraryCredential Credential, IReadOnlyList<LibraryEntry> Games)> FetchLibraryAsync(
        LibraryCredential credential, CancellationToken cancellationToken = default)
    {
        ValidateId(credential.PlatformUserId);
        if (credential.Platform != Platform || string.IsNullOrWhiteSpace(credential.AccessToken)) throw new LibrarySyncException(LibraryHttp.Failure);
        if (credential.ExpiresAtUtc is { } expires && expires <= DateTimeOffset.UtcNow.AddMinutes(1))
        {
            if (string.IsNullOrWhiteSpace(credential.RefreshToken)) throw new LibrarySyncException("Epic authorization expired. Link the library again.");
            credential = await ExchangeAsync(credential.PlatformUserId, "refresh_token", "refresh_token", credential.RefreshToken, cancellationToken);
        }
        await VerifyAsync(credential, cancellationToken);
        var entries = new Dictionary<string, LibraryEntry>(StringComparer.OrdinalIgnoreCase);
        var cursors = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        var pages = 0;
        do
        {
            if (++pages > 1000) throw new LibrarySyncException(LibraryHttp.Failure);
            using var document = await LibraryHttp.SendAsync(http, LibraryHttp.Get(
                "https://library-service.live.use1a.on.epicgames.com/library/api/public/items?includeMetadata=true&platform=Windows" +
                (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)), credential.AccessToken), cancellationToken);
            var root = document.RootElement;
            var records = LibraryHttp.Required(root, "records", JsonValueKind.Array);
            foreach (var item in records.EnumerateArray())
            {
                var ns = LibraryHttp.Text(item, "namespace");
                if (ns == "ue" || LibraryHttp.OptionalText(item, "sandboxType") == "PRIVATE") continue;
                var app = LibraryHttp.Text(item, "appName");
                if (entries.ContainsKey(app)) continue;
                var catalogId = LibraryHttp.Text(item, "catalogItemId");
                using var catalogDocument = await LibraryHttp.SendAsync(http, LibraryHttp.Get(
                    "https://catalog-public-service-prod06.ol.epicgames.com/catalog/api/shared/namespace/" + Uri.EscapeDataString(ns) +
                    "/bulk/items?id=" + Uri.EscapeDataString(catalogId) + "&country=US&locale=en-US&includeMainGameDetails=true", credential.AccessToken), cancellationToken);
                var catalog = LibraryHttp.Required(catalogDocument.RootElement, catalogId, JsonValueKind.Object);
                var categories = LibraryHttp.Required(catalog, "categories", JsonValueKind.Array).EnumerateArray()
                    .Select(category => LibraryHttp.Text(category, "path")).ToHashSet(StringComparer.Ordinal);
                if (!categories.Contains("applications") || categories.Overlaps(["plugins", "plugins/engine", "digitalextras"]) ||
                    catalog.TryGetProperty("mainGameItem", out var main) && main.ValueKind != JsonValueKind.Null && !categories.Contains("addons/launchable")) continue;
                string? cover = null;
                if (catalog.TryGetProperty("keyImages", out var images) && images.ValueKind == JsonValueKind.Array)
                    cover = images.EnumerateArray().Select(image => LibraryHttp.OptionalText(image, "url"))
                        .FirstOrDefault(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == "https" && uri.UserInfo.Length == 0);
                entries[app] = new LibraryEntry(app, LibraryHttp.Text(catalog, "title"),
                    "com.epicgames.launcher://apps/" + Uri.EscapeDataString(ns + ":" + catalogId + ":" + app) + "?action=launch&silent=true",
                    cover, CatalogNamespace: ns, CatalogItemId: catalogId);
            }
            cursor = LibraryHttp.OptionalText(LibraryHttp.Required(root, "responseMetadata", JsonValueKind.Object), "nextCursor");
            if (cursor is not null && !cursors.Add(cursor)) throw new LibrarySyncException(LibraryHttp.Failure);
        } while (cursor is not null);
        return (credential, entries.Values.ToArray());
    }

    private static void ValidateId(string id)
    {
        if (!Regex.IsMatch(id, "\\A[0-9a-fA-F]{32}\\z")) throw new LibrarySyncException("This profile requires its canonical 32-character Epic account ID.");
    }
}
