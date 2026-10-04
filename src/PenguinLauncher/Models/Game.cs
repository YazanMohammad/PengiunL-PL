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

    // Legacy scanners initialize/copy positional properties after construction.
    // Keep their defaults derived, while retaining explicit projection values.
    private InstallationStatus? _installationStatus;
    private bool? _canPlay;

    public InstallationStatus InstallationStatus
    {
        get => _installationStatus ?? (IsInstalled ? InstallationStatus.Installed : InstallationStatus.NotInstalled);
        init => _installationStatus = value;
    }
    public ImmutableArray<GameMembershipInfo> Memberships { get; init; } = [];
    public bool CanPlay
    {
        get => _canPlay ?? (IsInstalled &&
            (!string.IsNullOrWhiteSpace(LaunchUri) || !string.IsNullOrWhiteSpace(InstallPath)));
        init => _canPlay = value;
    }
    public bool CanInstall { get; init; }
}
