using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Services.Library;

internal static class LibraryLegacyIdentity
{
    internal static GameKey Key(Game game)
    {
        var id = game.PlatformGameId;
        var stable = game.Platform == Platform.Steam && !string.IsNullOrEmpty(id) && id.All(c => c is >= '0' and <= '9')
            || game.Platform == Platform.Riot && id is "valorant" or "league_of_legends" or "lor";
        return new(game.Platform, stable ? id : "legacy:" + game.Id);
    }
}
