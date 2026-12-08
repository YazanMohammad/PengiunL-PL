using PenguinLauncher.Models;
using PenguinLauncher.Services.AccountSwapper;
using PenguinLauncher.Services.Storage;
using PenguinLauncher.Services.LibrarySync;

namespace PenguinLauncher.Services.GameScanner;

/// <summary>
/// Orchestrates all platform-specific game scanners.
/// Runs all scanners in parallel and merges results.
/// </summary>
public class GameScannerService
{
    public const int CurrentLibraryOwnershipVersion = 1;
    private readonly IEnumerable<IGameScanner> _scanners;
    private readonly AccountSwapperService _accountSwapper;
    private readonly JsonStorageService _storage;
    private readonly ILogger<GameScannerService> _logger;
    private readonly LibrarySyncService? _libraries;

    public GameScannerService(
        IEnumerable<IGameScanner> scanners,
        AccountSwapperService accountSwapper,
        JsonStorageService storage,
        ILogger<GameScannerService> logger,
        LibrarySyncService? libraries = null)
    {
        _scanners = scanners;
        _accountSwapper = accountSwapper;
        _storage = storage;
        _logger = logger;
        _libraries = libraries;
    }

    /// <summary>
    /// Runs all platform scanners in parallel and returns the unified game list.
    /// Preserves existing account mappings from saved state.
    /// </summary>
    public async Task<List<Game>> ScanAllAsync()
    {
        var tasks = _scanners
            .Where(s => s.IsInstalled())
            .Select(async scanner =>
            {
                try
                {
                    _logger.LogInformation("Scanning {Platform}...", scanner.Platform);
                    var games = await scanner.ScanAsync();
                    _logger.LogInformation("Found {Count} games on {Platform}", games.Count, scanner.Platform);
                    return games;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error scanning {Platform}", scanner.Platform);
                    return new List<Game>();
                }
            });

        var results = await Task.WhenAll(tasks);
        var gamesDict = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);

        foreach (var game in results.SelectMany(g => g))
        {
            if (gamesDict.TryGetValue(game.Id, out var existing))
            {
                var mergedAccounts = new HashSet<string>(existing.AssociatedAccountIds, StringComparer.OrdinalIgnoreCase);
                foreach (var aid in game.AssociatedAccountIds) mergedAccounts.Add(aid);

                bool isInstalled = existing.IsInstalled || game.IsInstalled;
                string installPath = !string.IsNullOrEmpty(existing.InstallPath) ? existing.InstallPath : game.InstallPath;
                string? launchUri = !string.IsNullOrEmpty(existing.LaunchUri) ? existing.LaunchUri : game.LaunchUri;
                string? coverUrl = existing.CoverImageUrl ?? game.CoverImageUrl;
                string? bgUrl = existing.BackgroundImageUrl ?? game.BackgroundImageUrl;

                gamesDict[game.Id] = existing with
                {
                    IsInstalled = isInstalled,
                    InstallPath = installPath,
                    LaunchUri = launchUri,
                    CoverImageUrl = coverUrl,
                    BackgroundImageUrl = bgUrl,
                    AssociatedAccountIds = mergedAccounts.ToList()
                };
            }
            else
            {
                gamesDict[game.Id] = game;
            }
        }

        // Merge with existing state to preserve account mappings and associate accounts
        var state = await _storage.LoadAsync();
        var existingMappings = state.GameAccountMappings;
        var accounts = await _accountSwapper.GetAllAccountsAsync();
        state.Accounts = accounts;

        var accountsByPlatform = accounts.GroupBy(account => account.Platform).ToDictionary(
            group => group.Key,
            group => group.GroupBy(account => account.Id, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(owners => owners.Key, owners => owners.First().Id, StringComparer.OrdinalIgnoreCase));

        foreach (var game in gamesDict.Values.ToList())
        {
            var candidates = new HashSet<string>(game.AssociatedAccountIds, StringComparer.OrdinalIgnoreCase);
            if (existingMappings.TryGetValue(game.Id, out var accountId))
                candidates.Add(accountId);

            var owners = accountsByPlatform.TryGetValue(game.Platform, out var platformAccounts)
                ? candidates.Where(platformAccounts.ContainsKey).Select(id => platformAccounts[id]).ToList()
                : new List<string>();

            // Installation and active-session status do not establish ownership.
            gamesDict[game.Id] = game with { AssociatedAccountIds = owners };
        }

        var allGames = gamesDict.Values.ToList();
        state.Games = allGames;
        state.LastScan = DateTime.UtcNow;
        state.LibraryOwnershipVersion = CurrentLibraryOwnershipVersion;
        await _storage.SaveAsync(state);

        return _libraries is null ? allGames : await _libraries.ApplyAsync(allGames, accounts);
    }

    /// <summary>
    /// Returns cached games if available, otherwise triggers a scan.
    /// </summary>
    public async Task<List<Game>> GetGamesAsync(bool forceRescan = false)
    {
        if (!forceRescan)
        {
            var state = await _storage.LoadAsync();
            if (state.LibraryOwnershipVersion == CurrentLibraryOwnershipVersion &&
                (state.Games.Count > 0 || state.LastScan != DateTime.MinValue))
                return _libraries is null ? state.Games : await _libraries.ApplyAsync(state.Games, state.Accounts);
        }

        return await ScanAllAsync();
    }
}
