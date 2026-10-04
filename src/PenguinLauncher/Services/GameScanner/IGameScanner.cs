using PenguinLauncher.Models;
using System.Collections.Immutable;

namespace PenguinLauncher.Services.GameScanner;

/// <summary>
/// Interface for platform-specific game scanning.
/// Adapted from Playnite's library plugin architecture.
/// </summary>
public interface IGameScanner
{
    Platform Platform { get; }
    Task<List<Game>> ScanAsync();
    bool IsInstalled();
}

public interface IOutcomeGameScanner
{
    Task<LocalScanOutcome> ScanOutcomeAsync(CancellationToken cancellationToken);
}

public sealed record LocalScanOutcome(Platform Platform, string State, ImmutableArray<Game> Games,
    ImmutableArray<string> CoveredRoots);

public static class LocalScanStates
{
    public const string Complete = "complete";
    public const string Partial = "partial";
    public const string Unavailable = "unavailable";
    public const string Error = "error";
}
