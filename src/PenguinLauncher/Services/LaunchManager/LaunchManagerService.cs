using PenguinLauncher.Models;
using PenguinLauncher.Models.Library;
using PenguinLauncher.Services.GameScanner;
using PenguinLauncher.Services.Library;
using PenguinLauncher.Services.Storage;

namespace PenguinLauncher.Services.LaunchManager;

/// <summary>
/// Resolves projected library targets before explicitly invoking launch effects.
/// </summary>
public class LaunchManagerService(
    GameScannerService gameScanner,
    IStoredAccountCatalog catalog,
    JsonStorageService storage,
    ILaunchEffects effects,
    LibraryLaunchPolicy policy,
    ILogger<LaunchManagerService> logger)
{
    public async Task<ConflictInfo?> CheckForConflictAsync(string gameId)
    {
        var game = (await gameScanner.GetGamesAsync()).FirstOrDefault(g => g.Id == gameId);
        if (game is null) return null;
        var state = await storage.LoadAsync();
        state.GameAccountMappings.TryGetValue(game.Id, out var preferred);
        var decision = policy.Resolve(game, await catalog.ReadAsync(CancellationToken.None), null, preferred);
        return decision.FailureCode is null && decision.Candidates.Length > 1
            ? new ConflictInfo(game.Id, game.Name, [.. decision.Candidates]) : null;
    }

    public async Task<LaunchResult> LaunchGameAsync(LaunchRequest request)
    {
        try
        {
            var game = (await gameScanner.GetGamesAsync()).FirstOrDefault(g => g.Id == request.GameId);
            if (game is null)
                return new(false, $"Game not found: {request.GameId}", false);
            if (!HasAvailableAction(game))
                return new(false, "No validated launch or install action is available for this game.", false);

            var state = await storage.LoadAsync();
            state.GameAccountMappings.TryGetValue(game.Id, out var preferred);
            var accounts = await catalog.ReadAsync(CancellationToken.None);
            var decision = policy.Resolve(game, accounts, request.AccountId, preferred);
            if (decision.FailureCode is not null)
            {
                var message = decision.FailureCode switch
                {
                    "target_not_found" => "Selected account is unavailable.",
                    "target_platform_mismatch" => "Selected account belongs to a different platform.",
                    _ => "Selected account has no eligible library membership for this game."
                };
                return new(false, message, false);
            }
            if (decision.Candidates.Length > 1)
                return new(false, "Multiple library accounts are eligible. Please choose an account to launch.", false);

            logger.LogInformation("Launching game: {Game} ({Platform})", game.Name, game.Platform);
            var swapped = false;
            if (decision.TargetAccountId is not null)
            {
                var target = accounts.First(a => a.Id == decision.TargetAccountId);
                var active = await effects.GetActiveAccountAsync(game.Platform, CancellationToken.None);
                if (active is null || !active.Id.Equals(target.Id, StringComparison.OrdinalIgnoreCase))
                {
                    logger.LogInformation(
                        "Account mismatch detected! Active: {Active}, Target: {Target}. Hot-swapping launcher session...",
                        active?.DisplayName ?? "None", target.DisplayName);
                    if (!await effects.SwapAsync(game.Platform, target, CancellationToken.None))
                        return new(false, $"Failed to hot-swap to account: {target.DisplayName}", false);
                    swapped = true;
                    await effects.DelayAfterSwapAsync(CancellationToken.None);
                }
            }

            var launched = await effects.LaunchAsync(game, CancellationToken.None);
            return launched
                ? new(true, $"Launch requested for {game.Name}", swapped)
                : new(false, $"Failed to launch {game.Name}", swapped);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unexpected error launching game {GameId}", request.GameId);
            return new(false, $"Error launching game: {ex.Message}", false);
        }
    }

    private static bool HasAvailableAction(Game game) => game.InstallationStatus switch
    {
        InstallationStatus.Installed => game.CanPlay,
        InstallationStatus.NotInstalled => game.CanInstall,
        _ => false
    };
}
