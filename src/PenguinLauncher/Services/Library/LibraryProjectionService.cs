using System.Collections.Immutable;
using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Services.Library;

public sealed class LibraryProjectionException() : InvalidOperationException("Library identity is invalid.")
{
    public LibraryError Error { get; } = new("invalid_identity", "Library identity is invalid.");
}

public sealed class LibraryProjectionService
{
    public ImmutableArray<Game> Project(LibraryDocument document, ImmutableArray<Account> accounts)
    {
        // Reject ambiguous card/launch identity even if a caller bypasses snapshot-store validation.
        var keys = new HashSet<GameKey>();
        var publicIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var game in document.Games)
        {
            if (string.IsNullOrWhiteSpace(game.PublicId) || !keys.Add(game.Key) || !publicIds.Add(game.PublicId))
                throw new LibraryProjectionException();
        }

        var installations = document.Installations.ToDictionary(i => i.Key);
        var bindings = document.Bindings.ToDictionary(b => b.Id, StringComparer.Ordinal);
        var health = document.Health.ToDictionary(h => h.BindingId, StringComparer.Ordinal);
        var profiles = accounts.ToLookup(a => a.Id, StringComparer.OrdinalIgnoreCase);
        var memberships = document.Memberships.ToLookup(m => m.Key);

        return document.Games.OrderBy(g => g.Key.Platform).ThenBy(g => g.Key.ProductId, StringComparer.Ordinal).Select(fact =>
        {
            installations.TryGetValue(fact.Key, out var installation);
            var status = installation?.Status ?? InstallationStatus.Unknown;
            var eligible = ImmutableArray.CreateBuilder<GameMembershipInfo>();
            foreach (var membership in memberships[fact.Key])
            {
                if (membership.Evidence is not (MembershipEvidence.AuthenticatedLibrary or MembershipEvidence.LocalLibraryCache)
                    || membership.BindingId is null || !bindings.TryGetValue(membership.BindingId, out var binding)
                    || binding.Platform != fact.Key.Platform
                    || !string.Equals(binding.AppAccountId, membership.AppAccountId, StringComparison.OrdinalIgnoreCase)
                    || string.IsNullOrWhiteSpace(binding.ProviderId) || string.IsNullOrWhiteSpace(binding.Subject)
                    || !string.Equals(binding.Subject, membership.Subject, StringComparison.Ordinal))
                    continue;

                var account = profiles[membership.AppAccountId].FirstOrDefault(a => a.Platform == fact.Key.Platform);
                if (account is null)
                    continue;

                health.TryGetValue(binding.Id, out var bindingHealth);
                var disconnected = binding.State == BindingState.Disconnected;
                eligible.Add(new(account.Id, membership.Evidence, membership.ObservedAt,
                    disconnected || !string.IsNullOrEmpty(bindingHealth?.LastFailureCode), !disconnected));
            }

            var membershipInfo = eligible.OrderBy(m => m.AccountId, StringComparer.OrdinalIgnoreCase)
                .ThenBy(m => m.AccountId, StringComparer.Ordinal).ThenBy(m => m.Evidence).ToImmutableArray();
            var owners = membershipInfo.Select(m => m.AccountId).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            return new Game(fact.PublicId, fact.Name, fact.Key.Platform, installation?.InstallPath ?? "",
                fact.LaunchUri, fact.CoverImageUrl, fact.BackgroundImageUrl, owners, status == InstallationStatus.Installed)
            {
                PlatformGameId = fact.PlatformGameId,
                InstallationStatus = status,
                Memberships = membershipInfo,
                CanPlay = status == InstallationStatus.Installed &&
                    (!string.IsNullOrWhiteSpace(fact.LaunchUri) || !string.IsNullOrWhiteSpace(installation?.InstallPath)),
                CanInstall = status == InstallationStatus.NotInstalled && membershipInfo.Length > 0 &&
                    !string.IsNullOrWhiteSpace(fact.LaunchUri) && fact.InstallActionValidated
            };
        }).ToImmutableArray();
    }
}
