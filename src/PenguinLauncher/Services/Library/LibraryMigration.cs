using System.Collections.Immutable;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Services.Library;

public sealed class LibraryMigration(ILegacyStateReader reader, ILibrarySnapshotStore store, TimeProvider timeProvider)
{
    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        await store.UpdateAsync(async (document, ct) =>
        {
            if (document.LegacyMigrationComplete) return document;
            var legacy = await reader.ReadAsync(ct);
            var observedAt = timeProvider.GetUtcNow();
            var games = ImmutableArray.CreateBuilder<LibraryGame>();
            var installations = ImmutableArray.CreateBuilder<InstallationObservation>();
            var memberships = ImmutableArray.CreateBuilder<LibraryMembership>();
            foreach (var game in legacy.Games)
            {
                var key = LegacyKey(game);
                games.Add(new(key, game.Id, game.Name, game.CoverImageUrl, game.BackgroundImageUrl, game.LaunchUri, false)
                {
                    PlatformGameId = game.PlatformGameId
                });
                installations.Add(new(key, game.InstallPath, InstallationStatus.Unknown, observedAt, true));
                foreach (var accountId in game.AssociatedAccountIds.Distinct(StringComparer.OrdinalIgnoreCase))
                    memberships.Add(new(key, accountId, null, null, MembershipEvidence.Inferred, observedAt, "legacy"));
            }
            return document with
            {
                LegacyMigrationComplete = true,
                Games = document.Games.AddRange(games),
                Installations = document.Installations.AddRange(installations),
                Memberships = document.Memberships.AddRange(memberships)
            };
        }, cancellationToken);
    }

    private static GameKey LegacyKey(Game game)
    {
        var id = game.PlatformGameId;
        var stable = game.Platform == Platform.Steam && !string.IsNullOrEmpty(id) && id.All(c => c is >= '0' and <= '9')
            || game.Platform == Platform.Riot && id is "valorant" or "league_of_legends" or "lor";
        return new(game.Platform, stable ? id : "legacy:" + game.Id);
    }
}
