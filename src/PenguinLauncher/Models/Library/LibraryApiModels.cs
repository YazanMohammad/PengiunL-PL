using System.Collections.Immutable;

namespace PenguinLauncher.Models.Library;

public record GameMembershipInfo(string AccountId, MembershipEvidence Evidence,
    DateTimeOffset ObservedAt, bool IsStale, bool CanAutoSelect);
public record LibraryProviderCapabilities(string ProviderId, Platform Platform, bool SupportsSync);
public record LibraryAccountStatus(string AccountId, string Source, bool CanSync,
    DateTimeOffset? LastAttemptAt, DateTimeOffset? LastSuccessAt, string? FailureCode);
public record LibraryStatus(ImmutableArray<LibraryProviderCapabilities> Providers,
    ImmutableArray<LibraryAccountStatus> Accounts, string? WarningCode);
public record LibraryOperation(string Id, string AccountId, string State,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? FailureCode);
public record LibraryError(string Code, string Message);

public static class LibrarySources
{
    public const string LocalOnly = "local_only";
    public const string Cached = "cached";
    public const string Syncing = "syncing";
    public const string RefreshFailed = "refresh_failed";
    public const string Disconnected = "disconnected";
    public const string ProviderUnavailable = "provider_unavailable";
}

public static class LibraryOperationStates
{
    public const string Pending = "pending";
    public const string Running = "running";
    public const string Succeeded = "succeeded";
    public const string Failed = "failed";
    public const string Cancelled = "cancelled";
}
