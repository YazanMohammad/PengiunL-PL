using PenguinLauncher.Models;

namespace PenguinLauncher.Services.LibrarySync;

public record LibraryCredential(
    Platform Platform, string PlatformUserId, string AccessToken,
    string? RefreshToken = null, DateTimeOffset? ExpiresAtUtc = null)
{
    public override string ToString() => $"LibraryCredential {{ Platform = {Platform}, Authorization = [redacted] }}";
}

public record LibraryEntry(
    string PlatformGameId, string Name, string? LaunchUri = null,
    string? CoverImageUrl = null, string? BackgroundImageUrl = null,
    string? CatalogNamespace = null, string? CatalogItemId = null,
    string AccessKind = "Owned", List<string>? AlternateIds = null);

public record AccountLibrarySnapshot(
    string AccountId, Platform Platform, string PlatformUserId,
    DateTimeOffset LastSyncedAtUtc, List<LibraryEntry> Games, string? LinkId = null);

public record LibraryLinkInfo(string? AuthorizationUrl, string CredentialLabel, string Instructions);

public record LibraryStatus(
    string AccountId, Platform Platform, bool IsLinked,
    DateTimeOffset? LastSyncedAtUtc, int GameCount);

public interface IPlatformLibraryClient
{
    Platform Platform { get; }
    LibraryLinkInfo GetLinkInfo();
    Task<LibraryCredential> LinkAsync(string platformUserId, string credential, CancellationToken cancellationToken = default);
    Task<(LibraryCredential Credential, IReadOnlyList<LibraryEntry> Games)> FetchLibraryAsync(
        LibraryCredential credential, CancellationToken cancellationToken = default);
}
