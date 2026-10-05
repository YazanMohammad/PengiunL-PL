using PenguinLauncher.Helpers;
using PenguinLauncher.Models;
using PenguinLauncher.Services.AccountSwapper;

namespace PenguinLauncher.Services.LaunchManager;

public interface ILaunchEffects
{
    Task<Account?> GetActiveAccountAsync(Platform platform, CancellationToken ct);
    Task<bool> SwapAsync(Platform platform, Account account, CancellationToken ct);
    Task DelayAfterSwapAsync(CancellationToken ct);
    Task<bool> LaunchAsync(Game game, CancellationToken ct);
}

// The existing vendor/process mechanics are confined to explicit launch effects.
public sealed class LaunchEffects(AccountSwapperService accountSwapper, ILogger<LaunchEffects> logger) : ILaunchEffects
{
    public async Task<Account?> GetActiveAccountAsync(Platform platform, CancellationToken ct)
    {
        var swapper = accountSwapper.GetSwapper(platform);
        return swapper != null ? await swapper.GetActiveAccountAsync() : null;
    }

    public Task<bool> SwapAsync(Platform platform, Account account, CancellationToken ct) =>
        accountSwapper.SwapAccountAsync(platform, account);

    public Task DelayAfterSwapAsync(CancellationToken ct) => Task.Delay(2500, ct);

    public Task<bool> LaunchAsync(Game game, CancellationToken ct)
    {
        // Launch the game
        var launched = false;

        if (game.Platform == Platform.Riot)
        {
            var riotClientExe = FindRiotClientServicesExe();
            if (riotClientExe != null && !string.IsNullOrEmpty(game.PlatformGameId))
            {
                logger.LogInformation("Launching Riot game via RiotClientServices: {Game}", game.PlatformGameId);
                var proc = ProcessHelper.Launch(riotClientExe, $"--launch-product={game.PlatformGameId} --launch-patchline=live");
                launched = proc != null;
            }
        }

        if (!launched && !string.IsNullOrEmpty(game.LaunchUri) && !game.LaunchUri.StartsWith("riotclient://", StringComparison.OrdinalIgnoreCase))
        {
            // Launch via protocol URI (preferred)
            logger.LogInformation("Launching via URI: {Uri}", game.LaunchUri);
            var proc = ProcessHelper.LaunchUri(game.LaunchUri);
            launched = proc != null;
        }

        if (!launched && !string.IsNullOrEmpty(game.InstallPath))
        {
            // Direct exe launch as fallback
            var exePath = FindGameExecutable(game.InstallPath);
            if (exePath != null)
            {
                logger.LogInformation("Launching exe: {Path}", exePath);
                var proc = ProcessHelper.Launch(exePath);
                launched = proc != null;
            }
        }

        return Task.FromResult(launched);
    }

    private string? FindRiotClientServicesExe()
    {
        var candidates = new[]
        {
            @"C:\Riot Games\Riot Client\RiotClientServices.exe",
            @"E:\Riot Games\Riot Client\RiotClientServices.exe",
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Riot Games", "Riot Client", "RiotClientServices.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }

    /// <summary>
    /// Attempts to find the main game executable in an install directory.
    /// </summary>
    private string? FindGameExecutable(string installPath)
    {
        try
        {
            if (!Directory.Exists(installPath)) return null;

            // Look for common exe patterns
            var exes = Directory.GetFiles(installPath, "*.exe", SearchOption.TopDirectoryOnly);
            if (exes.Length == 1) return exes[0];

            // Prefer exes that don't look like installers/uninstallers/crash reporters
            var skipPatterns = new[] { "unins", "crash", "report", "setup", "install", "redist", "update" };
            var filtered = exes.Where(e =>
                !skipPatterns.Any(p => Path.GetFileNameWithoutExtension(e)
                    .Contains(p, StringComparison.OrdinalIgnoreCase)))
                .ToArray();

            return filtered.FirstOrDefault() ?? exes.FirstOrDefault();
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to scan for game executable in {Path}", installPath);
            return null;
        }
    }
}
