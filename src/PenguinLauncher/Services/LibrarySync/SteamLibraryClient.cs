using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using PenguinLauncher.Models;

namespace PenguinLauncher.Services.LibrarySync;

public sealed class SteamLibraryClient(HttpClient http) : IPlatformLibraryClient
{
    public Platform Platform => Platform.Steam;
    public LibraryLinkInfo GetLinkInfo() => new("https://steamcommunity.com/dev/apikey", "Steam Web API key",
        "Enter your Steam Web API key for this profile's SteamID64. Game details must be visible to the API. " +
        "This reads that SteamID's library; an API key is not proof that you control the Steam account and does not sign the Steam client in.");

    public async Task<LibraryCredential> LinkAsync(string platformUserId, string credential, CancellationToken cancellationToken = default)
    {
        var linked = new LibraryCredential(Platform, platformUserId, credential);
        await FetchLibraryAsync(linked, cancellationToken);
        return linked;
    }

    public async Task<(LibraryCredential Credential, IReadOnlyList<LibraryEntry> Games)> FetchLibraryAsync(
        LibraryCredential credential, CancellationToken cancellationToken = default)
    {
        if (credential.Platform != Platform || !ValidSteamId(credential.PlatformUserId) ||
            !Regex.IsMatch(credential.AccessToken, "\\A[0-9a-fA-F]{32}\\z"))
            throw new LibrarySyncException("A canonical SteamID64 and a 32-character Steam Web API key are required.");
        using var document = await LibraryHttp.SendAsync(http, LibraryHttp.Get(
            "https://api.steampowered.com/IPlayerService/GetOwnedGames/v1/?key=" + credential.AccessToken +
            "&steamid=" + credential.PlatformUserId + "&include_appinfo=true&include_played_free_games=true&format=json"), cancellationToken);
        var response = LibraryHttp.Required(document.RootElement, "response", JsonValueKind.Object);
        var countElement = LibraryHttp.Required(response, "game_count", JsonValueKind.Number);
        if (!countElement.TryGetInt32(out var count) || count < 0) throw new LibrarySyncException(LibraryHttp.Failure);
        if (!response.TryGetProperty("games", out var games))
        {
            if (count == 0) return (credential, Array.Empty<LibraryEntry>());
            throw new LibrarySyncException(LibraryHttp.Failure);
        }
        if (games.ValueKind != JsonValueKind.Array || games.GetArrayLength() != count) throw new LibrarySyncException(LibraryHttp.Failure);
        var entries = new Dictionary<string, LibraryEntry>(StringComparer.Ordinal);
        foreach (var game in games.EnumerateArray())
        {
            var app = LibraryHttp.Required(game, "appid", JsonValueKind.Number);
            if (!app.TryGetUInt32(out var appId) || appId == 0) throw new LibrarySyncException(LibraryHttp.Failure);
            var id = appId.ToString(CultureInfo.InvariantCulture);
            if (entries.ContainsKey(id)) throw new LibrarySyncException(LibraryHttp.Failure);
            entries[id] = new LibraryEntry(id, LibraryHttp.Text(game, "name"), "steam://rungameid/" + id,
                $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/library_600x900.jpg",
                $"https://cdn.cloudflare.steamstatic.com/steam/apps/{id}/library_hero.jpg");
        }
        return (credential, entries.Values.ToArray());
    }

    private static bool ValidSteamId(string value) =>
        ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) &&
        value == id.ToString(CultureInfo.InvariantCulture) && (id >> 56) == 1 &&
        ((id >> 52) & 15) == 1 && ((id >> 32) & 0xfffff) == 1 && (id & uint.MaxValue) != 0;
}
