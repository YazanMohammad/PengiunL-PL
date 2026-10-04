using System.Collections.Immutable;
using PenguinLauncher.Models.Library;

namespace PenguinLauncher.Models;

public record Game(
    string Id,
    string Name,
    Platform Platform,
    string InstallPath,
    string? LaunchUri,
    string? CoverImageUrl,
    string? BackgroundImageUrl,
    List<string> AssociatedAccountIds,
    bool IsInstalled = true
)
{
    /// <summary>
    /// Platform-specific game identifier (e.g., Steam AppId, Riot product name).
    /// </summary>
    public string PlatformGameId { get; init; } = string.Empty;

    public InstallationStatus InstallationStatus { get; init; } = IsInstalled
        ? InstallationStatus.Installed : InstallationStatus.NotInstalled;
    public ImmutableArray<GameMembershipInfo> Memberships { get; init; } = [];
    public bool CanPlay { get; init; } = IsInstalled &&
        (!string.IsNullOrWhiteSpace(LaunchUri) || !string.IsNullOrWhiteSpace(InstallPath));
    public bool CanInstall { get; init; }
}
