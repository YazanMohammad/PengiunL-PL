using System.Collections.Immutable;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.GameScanner;

namespace PenguinLauncher.Services.Library;

public sealed class LocalLibraryDiscovery(IEnumerable<IGameScanner> scanners, IInstallationProbe probe,
    ILibrarySnapshotStore store, LibraryMigration migration, IStoredAccountCatalog catalog,
    LibraryProjectionService projection, TimeProvider timeProvider)
{
    public async Task<ImmutableArray<Game>> RefreshAsync(CancellationToken cancellationToken)
    {
        await migration.EnsureAsync(cancellationToken);
        var accounts = await catalog.ReadAsync(cancellationToken);
        var outcomes = await Task.WhenAll(scanners.Select(scanner => ScanAsync(scanner, cancellationToken)));
        var result = await store.UpdateAsync(async (document, ct) =>
        {
            var games = document.Games.ToDictionary(g => g.Key);
            var publicKeys = document.Games.ToDictionary(g => (g.Key.Platform, g.PublicId), g => g.Key);
            var installations = document.Installations.ToDictionary(i => i.Key);
            var hints = document.Memberships.ToList();
            var observedAt = timeProvider.GetUtcNow();
            var seen = new HashSet<GameKey>();
            foreach (var outcome in outcomes)
            {
                foreach (var game in outcome.Games)
                {
                    ct.ThrowIfCancellationRequested();
                    var key = LibraryLegacyIdentity.Key(game);
                    if (publicKeys.TryGetValue((game.Platform, game.Id), out var establishedKey))
                    {
                        if (games.ContainsKey(key) && key != establishedKey) throw new LibraryProjectionException();
                        // Local metadata can enrich an established card, but cannot rekey its memberships.
                        key = establishedKey;
                    }
                    seen.Add(key);
                    games.TryGetValue(key, out var previous);
                    games[key] = new(key, previous?.PublicId ?? game.Id, game.Name,
                        game.CoverImageUrl ?? previous?.CoverImageUrl, game.BackgroundImageUrl ?? previous?.BackgroundImageUrl,
                        previous?.InstallActionValidated == true ? previous.LaunchUri : game.LaunchUri ?? previous?.LaunchUri,
                        previous?.InstallActionValidated ?? false)
                    {
                        PlatformGameId = string.IsNullOrEmpty(game.PlatformGameId) ? previous?.PlatformGameId ?? "" : game.PlatformGameId
                    };
                    publicKeys[(game.Platform, games[key].PublicId)] = key;
                    installations.TryGetValue(key, out var priorInstallation);
                    var path = string.IsNullOrWhiteSpace(game.InstallPath) ? priorInstallation?.InstallPath ?? "" : game.InstallPath;
                    var status = await probe.CheckAsync(path, ct);
                    installations[key] = new(key, path, status, observedAt, status == InstallationStatus.Unknown);
                    foreach (var accountId in game.AssociatedAccountIds.Distinct(StringComparer.OrdinalIgnoreCase))
                    {
                        if (!hints.Any(m => m.Key == key && m.Evidence == MembershipEvidence.Inferred &&
                            string.Equals(m.AppAccountId, accountId, StringComparison.OrdinalIgnoreCase)))
                            hints.Add(new(key, accountId, null, null, MembershipEvidence.Inferred, observedAt, "local_scan"));
                    }
                }
            }
            foreach (var prior in document.Installations)
            {
                if (seen.Contains(prior.Key)) continue;
                ct.ThrowIfCancellationRequested();
                var status = await probe.CheckAsync(prior.InstallPath, ct);
                if (status != InstallationStatus.Unknown && outcomes.Any(o => o.Platform == prior.Key.Platform &&
                    o.State == LocalScanStates.Complete && o.CoveredRoots.Any(root => Covers(root, prior.InstallPath))))
                    status = InstallationStatus.NotInstalled;
                installations[prior.Key] = prior with { Status = status, ObservedAt = observedAt, IsStale = status == InstallationStatus.Unknown };
            }
            return document with { Games = [.. games.Values], Installations = [.. installations.Values], Memberships = [.. hints] };
        }, cancellationToken);
        return projection.Project(result.Document, accounts);
    }

    private static async Task<LocalScanOutcome> ScanAsync(IGameScanner scanner, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try
        {
            if (!scanner.IsInstalled()) return new(scanner.Platform, LocalScanStates.Unavailable, [], []);
            var outcome = scanner is IOutcomeGameScanner explicitScanner
                ? await explicitScanner.ScanOutcomeAsync(ct)
                : new LocalScanOutcome(scanner.Platform, LocalScanStates.Partial, [.. await scanner.ScanAsync().WaitAsync(ct)], []);
            ct.ThrowIfCancellationRequested();
            if (outcome is null || outcome.Platform != scanner.Platform || outcome.Games.IsDefault || outcome.CoveredRoots.IsDefault ||
                outcome.State is not (LocalScanStates.Complete or LocalScanStates.Partial or LocalScanStates.Unavailable or LocalScanStates.Error) ||
                outcome.Games.Any(g => g is null || g.Platform != scanner.Platform || string.IsNullOrWhiteSpace(g.Id) || g.Name is null ||
                    g.AssociatedAccountIds is null || g.AssociatedAccountIds.Any(string.IsNullOrWhiteSpace)) ||
                outcome.CoveredRoots.Any(root => string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root)))
                return new(scanner.Platform, LocalScanStates.Error, [], []);
            return outcome.State is LocalScanStates.Error or LocalScanStates.Unavailable
                ? new(scanner.Platform, outcome.State, [], []) : outcome;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception) { return new(scanner.Platform, LocalScanStates.Error, [], []); }
    }

    private static bool Covers(string root, string path)
    {
        if (!Path.IsPathFullyQualified(path)) return false;
        var relative = Path.GetRelativePath(Path.GetFullPath(root), Path.GetFullPath(path));
        return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
    }
}
