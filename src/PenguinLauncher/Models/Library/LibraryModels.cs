using System.Collections.Immutable;

namespace PenguinLauncher.Models.Library;

public enum InstallationStatus { Installed, NotInstalled, Unknown }
public enum MembershipEvidence { AuthenticatedLibrary, LocalLibraryCache, Inferred }
public enum BindingState { Connected, Disconnected, LocalOnly }

public record GameKey(Platform Platform, string ProductId);

public record LibraryGame(GameKey Key, string PublicId, string Name, string? CoverImageUrl,
    string? BackgroundImageUrl, string? LaunchUri, bool InstallActionValidated)
{
    public string PlatformGameId { get; init; } = string.Empty;
}

public record LibraryBinding(string Id, string AppAccountId, Platform Platform,
    string ProviderId, string Subject, long Generation, BindingState State);

public record InstallationObservation(GameKey Key, string InstallPath,
    InstallationStatus Status, DateTimeOffset ObservedAt, bool IsStale);

public record LibraryMembership(GameKey Key, string AppAccountId, string? BindingId,
    string? Subject, MembershipEvidence Evidence, DateTimeOffset ObservedAt,
    string SourceRevision);

public record LibraryHealth(string BindingId, string? ActiveOperationId,
    DateTimeOffset? LastAttemptAt, DateTimeOffset? LastSuccessAt, string? LastFailureCode);

public record LibraryDocument(int SchemaVersion, long Revision, bool LegacyMigrationComplete,
    ImmutableArray<LibraryGame> Games, ImmutableArray<InstallationObservation> Installations,
    ImmutableArray<LibraryMembership> Memberships, ImmutableArray<LibraryBinding> Bindings,
    ImmutableArray<LibraryHealth> Health)
{
    public static LibraryDocument Empty { get; } = new(1, 0, false, [], [], [], [], []);
}
