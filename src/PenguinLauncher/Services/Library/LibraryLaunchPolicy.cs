using System.Collections.Immutable;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Services.Library;

public sealed record LibraryLaunchDecision(string? TargetAccountId, ImmutableArray<Account> Candidates, string? FailureCode);

public sealed class LibraryLaunchPolicy
{
    public LibraryLaunchDecision Resolve(Game game, ImmutableArray<Account> accounts,
        string? requestedAccountId, string? preferredAccountId)
    {
        var memberships = game.Memberships.Where(m => m.Evidence is
            MembershipEvidence.AuthenticatedLibrary or MembershipEvidence.LocalLibraryCache).ToArray();
        var explicitId = !string.IsNullOrEmpty(requestedAccountId) ? requestedAccountId : preferredAccountId;
        if (!string.IsNullOrEmpty(explicitId))
        {
            var target = accounts.FirstOrDefault(a => a.Id.Equals(explicitId, StringComparison.OrdinalIgnoreCase));
            if (target is null) return new(null, [], "target_not_found");
            if (target.Platform != game.Platform) return new(null, [], "target_platform_mismatch");
            if (memberships.Length > 0 && !memberships.Any(m => m.AccountId.Equals(target.Id, StringComparison.OrdinalIgnoreCase)))
                return new(null, [], "target_membership_required");
            return new(target.Id, [], null);
        }

        var candidates = accounts.Where(a => a.Platform == game.Platform && memberships.Any(m => m.CanAutoSelect &&
            m.AccountId.Equals(a.Id, StringComparison.OrdinalIgnoreCase))).ToImmutableArray();
        return new(candidates.Length == 1 ? candidates[0].Id : null, candidates, null);
    }
}
