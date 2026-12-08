using PenguinLauncher.Helpers;
using PenguinLauncher.Models;

namespace PenguinLauncher.Services.GameScanner;

/// <summary>
/// Scans for installed Steam games by reading registry and VDF files.
/// Heavily adapted from Playnite's SteamLibrary plugin:
///   - Registry path discovery via HKLM\SOFTWARE\Valve\Steam
///   - libraryfolders.vdf parsing for multi-drive library detection
///   - appmanifest_*.acf parsing for individual game metadata
///   - loginusers.vdf parsing for account detection
/// </summary>
public class SteamGameScanner : IGameScanner
{
    public Platform Platform => Platform.Steam;

    // Registry path where Steam stores its install location (Playnite approach)
    private const string SteamRegistryPath = @"HKLM\SOFTWARE\Valve\Steam";
    private const string SteamRegistryPath32 = @"HKLM\SOFTWARE\WOW6432Node\Valve\Steam";
    private const string SteamUserRegistryPath = @"HKCU\SOFTWARE\Valve\Steam";

    private static readonly HashSet<string> IgnoredAppIds = new(StringComparer.OrdinalIgnoreCase)
    {
        "7",       // Steam Client
        "760",     // Steam Community / Screenshots Overlay
        "218",     // Source SDK Base 2007
        "480",     // Spacewar (Steamworks SDK Test App)
        "228980",  // Steamworks Common Redistributables
        "241100",  // Steam Controller Configs
        "250820",  // SteamVR
        "1070560", // Steam Linux Runtime
        "1391110", // Steam Linux Runtime - Soldier
        "1628350", // Steam Linux Runtime - Sniper
        "2371090", // Steam Client WebHelper
        "228983",  // Steamworks Shared Depot
        "228984",
        "228985",
        "228986",
        "228987",
        "228988",
        "228989",
        "228990",
    };

    private readonly SteamMetadataService? _metadataService;
    private readonly ILogger<SteamGameScanner> _logger;
    private readonly string? _steamRoot;
    private readonly bool _resolveMetadata = true;

    public SteamGameScanner(SteamMetadataService metadataService, ILogger<SteamGameScanner> logger)
    {
        _metadataService = metadataService;
        _logger = logger;
    }

    // Explicit factory keeps the production DI constructor unchanged. No registry,
    // default Steam paths, persistent metadata cache or network are used by this seam.
    public static SteamGameScanner ForSteamRoot(string steamRoot, ILogger<SteamGameScanner> logger)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(steamRoot);
        return new SteamGameScanner(Path.GetFullPath(steamRoot), logger);
    }

    private SteamGameScanner(string steamRoot, ILogger<SteamGameScanner> logger)
    {
        _steamRoot = steamRoot;
        _logger = logger;
        _resolveMetadata = false;
    }

    private static bool IsIgnoredAppId(string appId)
    {
        return appId.Length <= 1 || IgnoredAppIds.Contains(appId);
    }

    public bool IsInstalled()
    {
        return GetSteamInstallPath() != null;
    }

    public async Task<List<Game>> ScanAsync()
    {
        var gamesDict = new Dictionary<string, Game>(StringComparer.OrdinalIgnoreCase);
        var steamPath = GetSteamInstallPath();
        if (steamPath == null) return gamesDict.Values.ToList();

        // 1. Read local ticket keys and per-account hidden collections. These are
        // association hints, not cryptographic or server entitlement verification.
        var accountTickets = GetAccountAppTickets(steamPath);
        var accountHiddenApps = GetAccountHiddenApps(steamPath);

        // 2. Collect local per-account library evidence for both installed and missing titles.
        var ownershipMap = GetAppOwnershipMap(steamPath, accountTickets, accountHiddenApps);

        // 3. Scan installed manifests and combine LastOwner with local account evidence.
        var libraryFolders = GetLibraryFolders(steamPath);
        var installedAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var libFolder in libraryFolders)
        {
            var steamAppsDir = Path.Combine(libFolder, "steamapps");
            if (!Directory.Exists(steamAppsDir)) continue;

            var manifests = Directory.GetFiles(steamAppsDir, "appmanifest_*.acf");
            foreach (var manifest in manifests)
            {
                try
                {
                    var game = ParseAppManifest(manifest, steamAppsDir, ownershipMap, accountHiddenApps);
                    if (game != null)
                    {
                        if (gamesDict.TryGetValue(game.Id, out var existing))
                        {
                            var mergedAccounts = new HashSet<string>(existing.AssociatedAccountIds, StringComparer.OrdinalIgnoreCase);
                            foreach (var aid in game.AssociatedAccountIds) mergedAccounts.Add(aid);
                            gamesDict[game.Id] = existing with { AssociatedAccountIds = mergedAccounts.ToList() };
                        }
                        else
                        {
                            gamesDict[game.Id] = game;
                        }

                        if (!string.IsNullOrEmpty(game.PlatformGameId))
                        {
                            installedAppIds.Add(game.PlatformGameId);
                            _metadataService?.CacheName(game.PlatformGameId, game.Name);
                        }
                    }
                }
                catch
                {
                    // Skip malformed manifests
                }
            }
        }

        // 4. Discover uninstalled / owned games from user account history
        var missingNames = new List<string>();

        foreach (var (appId, accounts) in ownershipMap)
        {
            if (IsIgnoredAppId(appId)) continue;
            var gameId = $"steam_{appId}";

            // Installed manifests already include the same per-account library evidence.
            if (installedAppIds.Contains(appId) || gamesDict.ContainsKey(gameId))
            {
                continue;
            }

            if (accounts.Count == 0) continue;

            var title = _metadataService?.GetName(appId) ?? $"Steam App {appId}";
            if (title == $"Steam App {appId}")
            {
                missingNames.Add(appId);
            }

            var coverUrl = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/header.jpg";
            var heroUrl = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_hero.jpg";

            var uninstalledGame = new Game(
                Id: gameId,
                Name: title,
                Platform: Platform.Steam,
                InstallPath: string.Empty,
                LaunchUri: $"steam://install/{appId}",
                CoverImageUrl: coverUrl,
                BackgroundImageUrl: heroUrl,
                AssociatedAccountIds: accounts.ToList(),
                IsInstalled: false
            )
            {
                PlatformGameId = appId
            };

            gamesDict[gameId] = uninstalledGame;
        }

        // 5. Resolve missing titles in background without blocking UI
        if (_resolveMetadata && _metadataService != null && missingNames.Count > 0)
        {
            _ = Task.Run(async () =>
            {
                try
                {
                    await _metadataService.ResolveMissingTitlesAsync(missingNames);
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "Background metadata resolution encountered error");
                }
            });
        }

        return gamesDict.Values.ToList();
    }

    /// <summary>
    /// Reads immediate appticket AppID keys from account-local configuration.
    /// Payloads and signatures are not validated; keys are only local association hints.
    /// </summary>
    private Dictionary<string, HashSet<string>> GetAccountAppTickets(string steamPath)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var userdataDir = Path.Combine(steamPath, "userdata");
        if (!Directory.Exists(userdataDir)) return map;

        foreach (var userDir in Directory.GetDirectories(userdataDir))
        {
            var folderName = Path.GetFileName(userDir);
            if (!uint.TryParse(folderName, out var accountId32)) continue;

            var steamId64 = 76561197960265728UL + accountId32;
            var accountId = $"steam_{steamId64}";
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            map[accountId] = set;

            var localConfigPath = Path.Combine(userDir, "config", "localconfig.vdf");
            if (!File.Exists(localConfigPath)) continue;

            try
            {
                var config = SteamLocalConfigReader.Parse(File.ReadAllText(localConfigPath))["UserLocalConfigStore"];
                var tickets = config?["apptickets"];
                if (tickets == null) continue;

                foreach (var (appId, ticket) in tickets.Children)
                {
                    // Only immediate ticket keys are hints. We neither decode nor
                    // validate the payload, and nested telemetry is not a ticket.
                    if (ticket.Value != null && IsLocalAppId(appId)) set.Add(appId);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read apptickets for account {AccountId}", accountId);
            }
        }

        return map;
    }

    /// <summary>
    /// Reads user-collections.hidden from cloud storage to identify games explicitly hidden by an account.
    /// </summary>
    private Dictionary<string, HashSet<string>> GetAccountHiddenApps(string steamPath)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var userdataDir = Path.Combine(steamPath, "userdata");
        if (!Directory.Exists(userdataDir)) return map;

        foreach (var userDir in Directory.GetDirectories(userdataDir))
        {
            var folderName = Path.GetFileName(userDir);
            if (!uint.TryParse(folderName, out var accountId32)) continue;

            var steamId64 = 76561197960265728UL + accountId32;
            var accountId = $"steam_{steamId64}";
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            map[accountId] = set;

            var jsonPath = Path.Combine(userDir, "config", "cloudstorage", "cloud-storage-namespace-1.json");
            if (!File.Exists(jsonPath)) continue;

            try
            {
                var content = File.ReadAllText(jsonPath);
                var hiddenIdx = content.IndexOf("\"user-collections.hidden\"", StringComparison.OrdinalIgnoreCase);
                if (hiddenIdx >= 0)
                {
                    var addedIdx = content.IndexOf("\"added\"", hiddenIdx, StringComparison.OrdinalIgnoreCase);
                    if (addedIdx >= 0)
                    {
                        var openBracket = content.IndexOf('[', addedIdx);
                        var closeBracket = content.IndexOf(']', openBracket);
                        if (openBracket >= 0 && closeBracket > openBracket)
                        {
                            var arrayStr = content.Substring(openBracket + 1, closeBracket - openBracket - 1);
                            var parts = arrayStr.Split(',');
                            foreach (var p in parts)
                            {
                                var clean = p.Trim().Trim('"');
                                if (IsLocalAppId(clean))
                                {
                                    set.Add(clean);
                                }
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to parse hidden games for account {AccountId}", accountId);
            }
        }

        return map;
    }

    /// <summary>
    /// Maps local app history and ticket keys to associated SteamID64s.
    /// Hidden filtering is per-account, without discarding other accounts' shared evidence.
    /// </summary>
    private Dictionary<string, HashSet<string>> GetAppOwnershipMap(
        string steamPath,
        Dictionary<string, HashSet<string>> accountTickets,
        Dictionary<string, HashSet<string>> accountHiddenApps)
    {
        var map = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var userdataDir = Path.Combine(steamPath, "userdata");
        if (!Directory.Exists(userdataDir)) return map;

        foreach (var userDir in Directory.GetDirectories(userdataDir))
        {
            var folderName = Path.GetFileName(userDir);
            if (!uint.TryParse(folderName, out var accountId32)) continue;

            var steamId64 = 76561197960265728UL + accountId32;
            var accountId = $"steam_{steamId64}";

            var hiddenSet = accountHiddenApps.TryGetValue(accountId, out var h) ? h : null;
            var localConfigPath = Path.Combine(userDir, "config", "localconfig.vdf");
            if (!File.Exists(localConfigPath)) continue;

            try
            {
                var content = File.ReadAllText(localConfigPath);
                ExtractAppIdsFromConfig(content, accountId, map, hiddenSet);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read localconfig for account {AccountId}", accountId);
            }
        }

        // A ticket key on one account does not invalidate another account's history:
        // local history may reflect shared access, and ticket payloads are not verified.
        // Include ticket-only titles even when this account has no apps history.
        foreach (var (accountId, tickets) in accountTickets)
        {
            accountHiddenApps.TryGetValue(accountId, out var hiddenSet);
            foreach (var appId in tickets) AddAccountEvidence(appId, accountId, map, hiddenSet);
        }

        return map;
    }

    private void ExtractAppIdsFromConfig(
        string content,
        string accountId,
        Dictionary<string, HashSet<string>> map,
        HashSet<string>? hiddenSet)
    {
        var config = SteamLocalConfigReader.Parse(content)["UserLocalConfigStore"];
        var apps = config?["Software"]?["Valve"]?["Steam"]?["apps"];
        if (apps == null) return;

        // Only immediate app objects count. Numeric telemetry keys and nested
        // sections named "apps" are not separate library entries.
        foreach (var (appId, app) in apps.Children)
        {
            if (app.Value != null || !IsLocalAppId(appId)) continue;
            AddAccountEvidence(appId, accountId, map, hiddenSet);
        }
    }

    private static bool IsLocalAppId(string appId) =>
        appId.Length >= 2 && appId.All(c => c is >= '0' and <= '9') &&
        uint.TryParse(appId, out var value) && value > 0 && !IsIgnoredAppId(appId);

    private static void AddAccountEvidence(
        string appId,
        string accountId,
        Dictionary<string, HashSet<string>> map,
        HashSet<string>? hiddenSet)
    {
        if (hiddenSet?.Contains(appId) == true) return;
        if (!map.TryGetValue(appId, out var accounts))
        {
            accounts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            map[appId] = accounts;
        }
        accounts.Add(accountId);
    }

    /// <summary>
    /// Finds Steam's install directory from the Windows Registry.
    /// Mirrors Playnite's SteamLibrary.GetSteamInstallationPath().
    /// </summary>
    private string? GetSteamInstallPath()
    {
        if (_steamRoot != null)
        {
            return Directory.Exists(_steamRoot) ? _steamRoot : null;
        }

        if (OperatingSystem.IsWindows())
        {
            var path = RegistryHelper.GetValue(SteamRegistryPath, "InstallPath")
                    ?? RegistryHelper.GetValue(SteamRegistryPath32, "InstallPath");

            if (path != null && Directory.Exists(path)) return path;

            var commonPaths = new[]
            {
                @"C:\Program Files (x86)\Steam",
                @"C:\Program Files\Steam",
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Steam")
            };

            return commonPaths.FirstOrDefault(Directory.Exists);
        }

        // Linux Steam locations (Native, Flatpak, Snap)
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var linuxPaths = new[]
        {
            Path.Combine(home, ".local", "share", "Steam"),
            Path.Combine(home, ".steam", "steam"),
            Path.Combine(home, ".steam", "root"),
            Path.Combine(home, ".var", "app", "com.valvesoftware.Steam", ".local", "share", "Steam"),
            Path.Combine(home, "snap", "steam", "common", ".local", "share", "Steam")
        };

        return linuxPaths.FirstOrDefault(Directory.Exists);
    }

    /// <summary>
    /// Parses libraryfolders.vdf to discover all Steam library locations.
    /// Adapted from Playnite's approach to multi-drive library scanning.
    /// </summary>
    private List<string> GetLibraryFolders(string steamPath)
    {
        var normalizedSteamPath = NormalizePath(steamPath);
        var folders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (Directory.Exists(normalizedSteamPath))
        {
            folders.Add(normalizedSteamPath);
        }

        var vdfPath = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(vdfPath)) return folders.ToList();

        try
        {
            var root = VdfParser.ParseFile(vdfPath);
            var libraryFolders = root["libraryfolders"];
            if (libraryFolders == null) return folders.ToList();

            foreach (var (_, entry) in libraryFolders.Children)
            {
                var rawPath = entry["path"]?.Value;
                if (!string.IsNullOrWhiteSpace(rawPath))
                {
                    var cleanPath = NormalizePath(rawPath);
                    if (Directory.Exists(cleanPath))
                    {
                        folders.Add(cleanPath);
                    }
                }
            }
        }
        catch
        {
            // Fallback: just use main Steam dir
        }

        return folders.ToList();
    }

    private static string NormalizePath(string path)
    {
        var clean = path.Replace(@"\\", @"\").Trim().TrimEnd('\\', '/');
        try
        {
            return Path.GetFullPath(clean);
        }
        catch
        {
            return clean;
        }
    }

    /// <summary>
    /// Parses an appmanifest_*.acf file to extract game information.
    /// Combines manifest LastOwner with local per-account library evidence.
    /// These associations can include shared access; no license verification is performed.
    /// </summary>
    private Game? ParseAppManifest(
        string manifestPath,
        string steamAppsDir,
        Dictionary<string, HashSet<string>> ownershipMap,
        Dictionary<string, HashSet<string>> accountHiddenApps)
    {
        var vdf = VdfParser.ParseFile(manifestPath);
        var appState = vdf["AppState"];
        if (appState == null) return null;

        var appId = appState["appid"]?.Value;
        var name = appState["name"]?.Value;
        var installDir = appState["installdir"]?.Value;

        if (string.IsNullOrEmpty(appId) || string.IsNullOrEmpty(name) || IsIgnoredAppId(appId)) return null;

        // Skip tools, demos, etc. by checking StateFlags (Playnite filter)
        var stateFlags = appState["StateFlags"]?.Value;
        if (stateFlags == "0") return null; // Not installed

        var fullInstallPath = installDir != null
            ? Path.Combine(steamAppsDir, "common", installDir)
            : string.Empty;

        // Steam CDN header image URL pattern
        var coverUrl = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/header.jpg";
        var heroUrl = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_hero.jpg";

        var associatedAccounts = ownershipMap.TryGetValue(appId, out var accounts)
            ? new HashSet<string>(accounts, StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        // LastOwner is a local installation hint, not an exclusive owner or a license.
        var lastOwner = appState["LastOwner"]?.Value;
        if (!string.IsNullOrEmpty(lastOwner) && lastOwner != "0")
        {
            var primaryOwnerId = $"steam_{lastOwner}";
            // Only add if not explicitly hidden by that account
            if (!accountHiddenApps.TryGetValue(primaryOwnerId, out var hidden) || !hidden.Contains(appId))
            {
                associatedAccounts.Add(primaryOwnerId);
            }
        }
        // No local account evidence means unknown, not the first logged-in account.
        // Keeping this empty also prevents hidden associations from being reintroduced.

        return new Game(
            Id: $"steam_{appId}",
            Name: name,
            Platform: Platform.Steam,
            InstallPath: fullInstallPath,
            LaunchUri: $"steam://rungameid/{appId}",
            CoverImageUrl: coverUrl,
            BackgroundImageUrl: heroUrl,
            AssociatedAccountIds: associatedAccounts.ToList()
        )
        {
            PlatformGameId = appId
        };
    }

    /// <summary>
    /// Reads Steam's loginusers.vdf to discover known accounts.
    /// Used by both Playnite (for game ownership) and TcNo (for account switching).
    /// </summary>
    public List<Account> GetKnownAccounts()
    {
        var accounts = new List<Account>();
        var steamPath = GetSteamInstallPath();
        if (steamPath == null) return accounts;

        var loginUsersPath = Path.Combine(steamPath, "config", "loginusers.vdf");
        if (!File.Exists(loginUsersPath)) return accounts;

        try
        {
            var root = VdfParser.ParseFile(loginUsersPath);
            var users = root["users"];
            if (users == null) return accounts;

            foreach (var (steamId, userData) in users.Children)
            {
                var accountName = userData["AccountName"]?.Value ?? "Unknown";
                var personaName = userData["PersonaName"]?.Value ?? accountName;
                var mostRecent = userData["MostRecent"]?.Value == "1";

                accounts.Add(new Account(
                    Id: $"steam_{steamId}",
                    DisplayName: personaName,
                    Platform: Platform.Steam,
                    PlatformUserId: steamId,
                    IsActive: mostRecent
                ));
            }
        }
        catch
        {
            // Return empty if parsing fails
        }

        return accounts;
    }
}
