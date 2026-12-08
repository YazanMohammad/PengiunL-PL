# Scanners, metadata, storage, and launch-manager reference

## Scope and inspection boundary

- Repository: `C:/Users/Yzn/Desktop/project/PengiunL-PL`.
- Inventory: `C:/Users/Yzn/AppData/Local/hermes/cache/scratch/penguin-project-study/inventory.json`, captured `2026-10-14T09:03:54.333186+03:00`, recorded HEAD `c0c2de3e173683822e872d1e18315db8d00d437f`.
- Fully read every file in `scanners-storage-launch`: **10 files, 2,349 lines, 93,623 bytes**. SHA-256 comparisons against the inventory matched all ten sources. This is static source inspection, not a claim of runtime correctness.
- No application, live scanner, account discovery/switching method, metadata request, protocol handler, or launcher was executed. No repository file was modified. Only this scratch reference and its coverage JSON are deliverables.
- Evidence uses repository-relative `path:line` or `path:start-end`. URLs below are **literal source values**, not verified service availability or authoritative platform documentation.
- Supplemental full reads: `Program.cs`; `Models/{Account,AppState,Game,LaunchRequest,Platform}.cs`; `Helpers/{ProcessHelper,RegistryHelper,VdfParser}.cs`; `Services/AccountSwapper/AccountSwapperService.cs`; `Endpoints/{AccountEndpoints,GameEndpoints,LaunchEndpoints}.cs` (all under `src/PenguinLauncher/`). Supplemental partial reads, explicitly not assigned-file full-read coverage: `SteamAccountSwapper.cs:1-125`, `EpicAccountSwapper.cs:1-110`, `EAAccountSwapper.cs:1-105`, `RiotAccountSwapper.cs:1-125`.

### Assigned-file ledger

| File under `src/PenguinLauncher/Services/` | Lines | Role |
|---|---:|---|
| `GameScanner/EAGameScanner.cs` | 303 | EA registry/directory discovery, installer XML, static artwork |
| `GameScanner/EpicGameScanner.cs` | 319 | Epic item manifests, directory heuristics, ownership cache |
| `GameScanner/GameScannerService.cs` | 154 | Scanner selection, merge, account enrichment, persistence/cache |
| `GameScanner/IGameScanner.cs` | 14 | Platform scanner contract |
| `GameScanner/LinuxDesktopScanner.cs` | 155 | Linux desktop-entry game discovery and exec commands |
| `GameScanner/RiotGameScanner.cs` | 218 | Riot client-install JSON and fixed-drive product directories |
| `GameScanner/SteamGameScanner.cs` | 639 | Steam roots/libraries/manifests, accounts, ownership/hidden heuristics |
| `GameScanner/SteamMetadataService.cs` | 238 | Seeded/persisted title cache and background HTTP resolution |
| `LaunchManager/LaunchManagerService.cs` | 247 | Conflict/target account selection, swap, process launch |
| `Storage/JsonStorageService.cs` | 62 | Mutable JSON application state and per-instance serialization lock |

## 1. Composition, data contract, and end-to-end flow

`IGameScanner` exposes `Platform`, `Task<List<Game>> ScanAsync()`, and `bool IsInstalled()` only: no cancellation token, progress contract, ownership confidence, or structured partial-result/error contract (`src/PenguinLauncher/Services/GameScanner/IGameScanner.cs:9-14`). The production container registers storage, metadata, scanners, account orchestration, and launch manager as singletons. Scanner enumeration order is Steam, Riot, Epic, EA, LinuxNative; swappers are Steam, Riot, Epic, EA, with no LinuxNative swapper (`src/PenguinLauncher/Program.cs:55-77`).

A `Game` is a record with `Id`, `Name`, `Platform`, `InstallPath`, nullable `LaunchUri`/artwork, a **mutable** `List<string> AssociatedAccountIds`, and `IsInstalled=true` by default. `PlatformGameId` defaults to empty. Thus Steam manifest and Linux desktop constructions that omit installation status inherit true; record copying is not deep immutability (`src/PenguinLauncher/Models/Game.cs:3-18`). Platform enum values are Steam, Riot, Epic, EA, LinuxNative (`src/PenguinLauncher/Models/Platform.cs:3-9`). Accounts contain an independent account ID/platform-user-ID and active flag; session backup path and last-login are optional (`src/PenguinLauncher/Models/Account.cs:3-19`).

Normal library flow is cache load → scan if empty or forced → selected scanners → duplicate merge → persisted user mappings and available account enrichment → replace persisted game list/set LastScan/save. Launch flow loads persisted games first, refreshes only through ordinary cache-aware `GetGamesAsync`, selects an account, optionally swaps, then starts a protocol/direct executable. HTTP surfaces are GET `/api/games/` with optional `rescan`, POST `/api/games/scan`, GET `/api/launch/preflight/{gameId}`, POST `/api/launch/` (`src/PenguinLauncher/Endpoints/GameEndpoints.cs:9-35`; `src/PenguinLauncher/Endpoints/LaunchEndpoints.cs:10-54`).

**Safety boundary:** scan-only is not read-only/offline in the ordinary sense. The `ScanOnly` mode directly calls `ScanAllAsync`, which saves state and may schedule Steam HTTP metadata. Account enumeration inside scans/preflight/launch may bootstrap accounts, save state, and back up session files. Epic, EA, Riot available-account methods do those writes when their platform has no saved accounts (`src/PenguinLauncher/Program.cs:83-96`; `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:87-90,133-135`; `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:165-178`; `src/PenguinLauncher/Services/AccountSwapper/EpicAccountSwapper.cs:40-67`; `src/PenguinLauncher/Services/AccountSwapper/EAAccountSwapper.cs:43-70`; `src/PenguinLauncher/Services/AccountSwapper/RiotAccountSwapper.cs:54-77`). This is why no apparently diagnostic runtime mode was used in this study.

## 2. SteamGameScanner.cs — discovery and identity

### Launcher-root gate and path precedence

`IsInstalled` means a discoverable Steam directory exists, not that Steam is running or its executable exists. Scan recomputes that root and returns empty if absent (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:60-69`).

On Windows it reads `HKLM\SOFTWARE\Valve\Steam` / `InstallPath`, null-coalescing to `HKLM\SOFTWARE\WOW6432Node\Valve\Steam` / `InstallPath`. It checks the single resulting path for directory existence, then tries `C:\Program Files (x86)\Steam`, `C:\Program Files\Steam`, and `<LocalApplicationData>/Steam`. A non-null but nonexistent first registry path prevents the second registry value from being examined; defaults still run. `HKCU\SOFTWARE\Valve\Steam` is declared but **unused by this scanner** (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:18-21,420-436`).

For any non-Windows OS (not exclusively Linux), roots are tried in order: `~/.local/share/Steam`, `~/.steam/steam`, `~/.steam/root`, `~/.var/app/com.valvesoftware.Steam/.local/share/Steam`, `~/snap/steam/common/.local/share/Steam`. Only the first existing root is used, so simultaneously installed native/Flatpak/Snap roots are not combined and no macOS-specific root is implemented (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:439-450`).

### Libraries and VDF behavior

The selected root itself is included. `<Steam>/steamapps/libraryfolders.vdf` is parsed, reading root `libraryfolders` and each child object's `path`; only existing normalized directories are added. Normalization replaces doubled backslashes, trims whitespace/trailing slash/backslash, and attempts `Path.GetFullPath`, returning the cleaned text on failure. HashSet comparison is case-insensitive on all OSes. Old scalar numeric library-folder entries are not handled because the implementation expects an object's `path` child. Parsing failure silently falls back to known root (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:457-507`).

The VDF dependency tokenizes quoted strings and braces, stores children case-insensitively, overwrites duplicate keys, and does not explicitly validate balanced structure, handle escaped quote syntax, or remove comment text before tokenization. Source-path normalization compensates for doubled path separators but is not a general VDF unescape implementation (`src/PenguinLauncher/Helpers/VdfParser.cs:13-26,31-94,123-127`).

### Known accounts and userdata identity

`<Steam>/config/loginusers.vdf` → `users` children → `steam_<child steamId>` account ID. `AccountName` defaults to `Unknown`, `PersonaName` defaults to AccountName, `MostRecent == "1"` sets scanner account activity. Child keys are not numerically validated. The list is kept in VDF child order, **not sorted by MostRecent**. Exceptions can return a partially accumulated list rather than strictly empty (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:602-638`).

Numeric directory names under `<Steam>/userdata` are parsed as `uint` Steam account IDs; SteamID64 is computed in source as `76561197960265728UL + accountId32`; account IDs are `steam_<SteamID64>`. Each of the ticket, hidden-app, and history passes independently enumerates userdata directories (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:188-205,253-270,312-331`). A userdata account not present in loginusers can still contribute history owners, but installed co-owner iteration is restricted to the loginusers-derived list (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:72-78,562-574`).

### App IDs excluded

Any app ID of length at most one is ignored, plus this exact set: `7`, `760`, `218`, `480`, `228980`, `241100`, `250820`, `1070560`, `1391110`, `1628350`, `2371090`, `228983`, `228984`, `228985`, `228986`, `228987`, `228988`, `228989`, `228990`. The installed-manifest path does not otherwise require an all-digit ID (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:23-57,527-535`).

### Installed manifests, status, artwork, and duplicate behavior

For each library, top-level `<library>/steamapps/appmanifest_*.acf` files are parsed under `AppState`. Required fields are nonempty `appid` and `name`; `installdir` may be absent. Only `StateFlags == "0"` is rejected; missing/other flags are accepted. Despite the comment about tools/demos, this does not implement a product-type filter or completed-installation bit-mask test. Installation directories/executables are not checked (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:84-94,523-539`).

Game identity is `steam_<appid>`, PlatformGameId is raw appid, path is `<steamapps>/common/<installdir>` or empty, URI `steam://rungameid/<appid>`, status is model-default true. Cover is `https://cdn.cloudflare.steamstatic.com/steam/apps/<appid>/header.jpg`; hero substitutes `library_hero.jpg`. No artwork download or existence check occurs here (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:537-543,583-595`).

Multiple installed manifests for the same game keep the first record's name/path/URI/status/art and union owners. Every parsed occurrence still calls `CacheName`, so the last manifest name can win in the separate metadata dictionary even when the first manifest name wins in returned games. Per-manifest exceptions are silently skipped; outer directory enumeration is not individually protected (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:89-119`).

### Installed account assignment: implementation, not claimed cryptographic validation

1. A nonempty/nonzero `LastOwner` is prefixed `steam_` and added unless that account's hidden set contains this app. LastOwner is not checked against loginusers, numeric syntax, or a license service.
2. Each loginusers-derived account is added as a co-owner only when its extracted local ticket set contains this app and its hidden set does not.
3. If none remain and there are known accounts, **the first known account** is added. This fallback neither chooses MostRecent nor re-checks hidden exclusions, and can re-associate a game that all matching accounts hid.

Evidence: `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:545-581`. Subsequent orchestrator fallback may attach an active/first Steam account when the returned ownership list is empty (`src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:116-128`).

Ticket extraction reads `<userdata>/<uint>/config/localconfig.vdf`, finds the first literal `"apptickets"`, takes a brace-balanced substring, and regex-matches numeric quoted keys followed by a quoted value. It **does not parse or verify ticket payloads, signatures, server origin, expiration, revocation, or ticket validity**. The comments calling these cryptographically verified ownership are stronger than the executable behavior. Empty/forged local values can still contribute numeric keys (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:184-186,209-239`).

### Hidden applications

Reads `<userdata>/<uint>/config/cloudstorage/cloud-storage-namespace-1.json` as text, locates `"user-collections.hidden"`, then the next `"added"`, then the first bracket pair, comma-splits the contents and applies whitespace trim only. It is **not JSON parsing**: quoted app IDs retain quotes and will not match ordinary raw app IDs; removed entries/deltas and structural nesting are ignored, and the searched `added` section is not bounded to the hidden object. Malformed reads log warnings. Fallback ownership can undo hiding as noted above (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:269-302,576-580`).

### Uninstalled/history-derived library

Each localconfig is scanned for every `"apps"` section using raw brace counting; regex matches numeric 2–8-digit keys followed by `{` anywhere in that section, not just its immediate app children. Ignored IDs and exact hidden-set matches are excluded. Accounts are unioned per app. This is historical local configuration, **not a complete owned-games entitlement API**; ticket-only titles absent from apps sections are not added (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:329-342,368-414`).

When an app appears for multiple accounts, owners narrow to ticket holders only if at least one holder exists and not all candidate accounts have keys. Single-account history is retained without a ticket; if no candidate has a ticket, all candidates remain (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:344-365`).

Already installed IDs are skipped, so history owners do not overwrite installed-owner assignments. Remaining titles use cached name or `Steam App <appid>`, empty InstallPath, `steam://install/<appid>`, the Steam CDN image templates, extracted owner IDs, and explicit `IsInstalled=false`. These entries can launch an **installer** rather than gameplay; the launch manager does not branch on IsInstalled (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:125-163`; `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:159-191`). Missing names start an untracked `Task.Run` that catches/logs top-level errors; no cancellation, await-at-shutdown, refresh event, or returned-game name rewrite exists (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:165-181`).

## 3. SteamMetadataService.cs — cache/network/lifecycle

- Cache path is `<ApplicationData>/PenguinLauncher/steam_app_names.json` (Windows roaming APPDATA through the special-folder API; no explicit XDG override). It is static, not dependency-injected. In-memory cache is `ConcurrentDictionary<string,string>` with case-insensitive keys (`src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:12-19`).
- Constructor seeds 96 literal KnownTitles entries then loads a JSON dictionary, with persisted values overriding seeds. File parse/read failure logs a warning and leaves seeded/previously copied values; no quarantine or repair. The appendix preserves all seed ID/title pairs. Names are accepted from disk without semantic validation (`src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:23-121,123-156`).
- `GetName` returns cached value or `Steam App <appid>`; `CacheName` only rejects blank names, updates memory, and **does not save** (`src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:177-187`).
- Owned HTTP client has a four-second timeout and User-Agent `PenguinLauncher/1.0 (Windows NT 10.0; Win64; x64)` on every OS. There is no IDisposable/IAsyncDisposable implementation or HttpClient-factory integration in this class (`src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:10-20,123-128`).
- `ResolveMissingTitlesAsync(appIds, maxToResolve=100)` applies default `Distinct`, removes already cached IDs, takes at most the supplied count, and returns without saving if zero remain. Each invocation creates its own semaphore of four. Concurrent invocations can therefore exceed a global four-request limit and request the same uncached app concurrently (`src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:193-206`).
- Request is `https://store.steampowered.com/api/appdetails?appids=<id>&filters=basic`. It uses GET without credential/API-key handling. Only matching root appid + true success + data.name with a nonblank string updates the cache. HTTP/JSON/timeout/rate-limit errors are silently swallowed. No retry, rate-limit backoff, TTL, negative caching, localization/region parameters, provenance, or cancellation token is implemented (`src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:209-232`).
- After all selected tasks finish, `SaveCache` synchronously creates the directory, serializes the entire concurrent dictionary as indented JSON, and overwrites the target directly. It catches/logs failures but has no temp-file replace, file lock, backup, or cross-process coordination (`src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:159-174,235-236`). Concurrent writes from distinct background runs can contend or lose a later snapshot; dictionary thread-safety is not file-write atomicity.
- Installed names learned without an actual missing-title batch are not persisted: source search found `SaveCache` is called only at the end of resolver, and that resolver returns early when its filtered missing list is empty (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:111,172`; `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:201,236`). There is no shutdown flush in fully read Program.cs.
- Background resolution changes only name cache, not previously returned/persisted Game records. `GetGamesAsync` returns any nonempty saved library indefinitely, so resolved names need a rescan to appear; no LastScan expiration rule exists (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:138-149,165-181`; `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:143-152`).
- Internal catalog inconsistency: metadata seed `1238860` says `Battlefield 2042`, whereas EA's `Battlefield 4` entry constructs artwork using Steam app `1238860`. These are literal source mappings; this study does not resolve which external catalog fact is correct (`src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:75`; `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:39-42`).

## 4. EpicGameScanner.cs — manifests, directory guesses, ownership cache

### Gate and paths

`IsInstalled` succeeds if a manifest directory exists, registry `AppDataPath` is merely non-null, or `<LocalApplicationData>/EpicGamesLauncher/Saved/Data` exists (`src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:55-57,306-317`). Registry key is `HKLM\SOFTWARE\WOW6432Node\Epic Games\EpicGamesLauncher`. Manifest lookup first uses `<CommonApplicationData>/Epic/EpicGamesLauncher/Data/Manifests`, then `<registry AppDataPath>/Manifests` if it exists. `GetEpicLauncherPath` actually returns AppDataPath without executable/path validation (`src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:19,290-308`). A games-only directory on another drive does not satisfy this gate, so the otherwise implemented drive scan can be skipped.

### Stage 1: .item files

Top-level `*.item` JSON requires `DisplayName`, `InstallLocation`, `AppName` properties; display/app must be nonempty. Optional CatalogNamespace/CatalogItemId default to empty strings. Missing/wrong-type required fields skip the file through the catch. Game ID `epic_<AppName>`, PlatformGameId AppName, raw install location (or empty), status true only for a nonempty existing directory, account IDs initially empty. Protocol is `com.epicgames.launcher://apps/<CatalogNamespace>%3A<CatalogItemId>%3A<AppName>?action=launch&silent=true`; only the delimiters are encoded, not arbitrary field content. Even missing optional catalog fields produce that three-part shape (`src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:68-109`). Duplicate IDs overwrite earlier manifest records in enumeration order. JsonDocument is not disposed in this method.

### Stage 2: fixed-drive directories

For every ready fixed drive, checks immediate child directories under `<drive>/Epic Games`, `<drive>/Program Files/Epic Games`, `<drive>/Games/Epic Games`. Skips only directory names Launcher, DirectXRedist, GameInputRedist. Any other directory is treated as a game; no `.egstore`, manifest, executable, or entitlement validation is required. Identity is `epic_<folderName>`, display/platform ID is the folderName, launch is the one-component `com.epicgames.launcher://apps/<folderName>?action=launch&silent=true`, status true. It fills absent IDs only, so it does not repair a manifest with a stale path for the same ID. Different app and folder names produce duplicate conceptual titles (`src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:115-164`).

### Stage 3: OC ownership cache

Top-level `<LocalApplicationData>/EpicGamesLauncher/Saved/Data/OC_*.dat` files are read as bytes → ASCII → nonprintable characters replaced with spaces. Filename without extension after `OC_` becomes raw user ID and account ID `epic_<userId>`; no verification that it exists in saved accounts (`src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:167-190`).

Regex attempts optional alphanumeric/underscore/hyphen namespace + `!`, exactly 32 lowercase hexadecimal item-ID characters, whitespace, and a 2–35-character ASCII title-like field. Name is trimmed and split at a run of at least two whitespace characters; `QuixelBridge*`, `FabPlugin*`, blank names are rejected. `UE_` names become `Unreal Engine ` plus underscore-to-dot version. AppKey strips spaces from the cleaned name; **it is not an actual AppName lookup**. Identity `epic_<appKey>` can diverge from installed .item identity and from raw folder identities (`src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:193-216`).

Installation detection probes only `<drive>/Program Files/Epic Games/<cleanName>` and `<drive>/Epic Games/<cleanName>`; it omits the earlier `Games/Epic Games` root. Protocol is namespace/item/appKey three-part if namespace and item are nonempty, otherwise appKey only. On an existing matching game it appends account ID case-insensitively and **does not update name/path/status/protocol/artwork**; otherwise adds an installed or uninstalled game from those probes (`src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:218-258`). This is best-effort binary-cache scraping, not signed entitlement decoding. Non-ASCII titles, long names, app aliases, plugins, and incidental 32-hex sequences may be missed/misclassified.

### Artwork and error boundaries

Known art keys are Fortnite, RocketLeague, FallGuys, GrandTheftAutoV, GenshinImpact, UE_5; dictionary Name values are not used to rename games. Exact app key first, then display/app substring of the key, otherwise null. A display name containing spaces does not automatically match a concatenated key (`src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:21-53,271-287`). Full literal cover/hero URLs are in the appendix. Scan makes no HTTP requests itself.

Per-.item, per-folder, per-OC-file failures are swallowed. `Directory.GetFiles` for manifest and OC roots is outside those item catches, and `DriveInfo.GetDrives`/IsReady enumeration can also escape; orchestrator converts an escaped scanner error to an empty platform result (`src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:68-71,115-117,173-178,261-264`; `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:47-50`). No Windows OS guard is present; special folders/drive checks can run on Linux if its gate happens to pass.

## 5. EAGameScanner.cs — registry, drive scan, installer identity

### Installation gate

EA launcher root reads `HKLM\SOFTWARE\Electronic Arts\EA Desktop` / `InstallLocation`, otherwise `HKLM\SOFTWARE\WOW6432Node\Origin` / `ClientPath`. For any non-null value it takes `Path.GetDirectoryName` and accepts that existing **parent**. If InstallLocation is already a directory this can return its parent, not the launcher root. Defaults are `C:\Program Files\Electronic Arts\EA Desktop`, `C:\Program Files (x86)\Origin` (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:19-20,274-291`).

`IsInstalled` otherwise accepts any subkeys under only `HKLM\SOFTWARE\EA Games` or `HKLM\SOFTWARE\Respawn`. These gate checks omit WOW6432Node/Electronic Arts game registries and the implemented filesystem candidates, so a launcherless/files-only install can be skipped (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:61-63,294-301`).

### Three discovery passes

1. Immediate subkeys under six bases: `HKLM\SOFTWARE\EA Games`, its `WOW6432Node` counterpart, `HKLM\SOFTWARE\Respawn`, its `WOW6432Node` counterpart, `HKLM\SOFTWARE\Electronic Arts`, its `WOW6432Node` counterpart. Install path uses `Install Dir ?? InstallDir ?? Path`, name `DisplayName ?? GameName ?? subkey`; an existing nonempty directory is passed to parser. There is no requirement for an EA-specific file and no exclusion for launcher/tool keys (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:71-103`).
2. Every ready fixed drive: immediate children under `EA`, `EA Games`, `Origin Games`, `Games\EA`, `Program Files\EA Games`, `Program Files (x86)\Origin Games`. Folder basename is fallback name and content ID; any child can become a game even without installer metadata. Each target's iteration catches and suppresses errors (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:106-135`).
3. Immediate directories under `<CommonApplicationData>/Origin/LocalContent` are used as title names to re-read `Install Dir` under the native/WOW6432Node EA Games registries. **No LocalContent file or InstallData manifest is read**, contrary to the class overview. It adds only when the registry points to an existing installation (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:138-169`; overview `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:12-13`).

Dictionary is case-insensitive; **first ID wins** across all passes. Two representations of the same installation with different fallback IDs can survive as duplicates (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:68,98-100,125-127,159-161`).

### Parsing, IDs, protocol, status

Optional `<gameDir>/__Installer/installerdata.xml` is read as text. Case-insensitive, single-line regex extracts `contentID` (or contentId) and `gameTitle` (or title), allowing attributes. This is not a real XML parser: entities, namespace prefixes, nested markup/CDATA, and structural validation are not handled. Fallbacks are registry subkey/folder name. Title cleaning removes ™ and ® and performs literal replacements `T 1`→` 1`, `T V`→` V`, `4T`→`4`; empty titles rejected (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:175-197,245-271`).

Content ID removes all characters outside `[a-zA-Z0-9_\.-]`; if empty it becomes lowercased display name with spaces replaced by underscores. Game/account domains both use `ea_` prefixes but are separate model lists. Game ID `ea_<contentId>`, PlatformGameId contentId, path gameDir, protocol `origin://launchgame/<contentId>`, status true, empty initial owners. A name-derived fallback is not verified as a usable EA launch content ID (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:195-237`).

Art table maps `194908`→Apex Legends/Steam app1172470; `1026023`→Battlefield 1/1238840; `196216`→Battlefield V/1238810; `1007968`→Battlefield 4/1238860; `1016754`→Titanfall 2/1237970; `1222670`→The Sims 4/1222670; `1172380`→STAR WARS Jedi: Fallen Order/1172380. Exact content-ID match also replaces title with table Name; otherwise exact/contains display-name match supplies artwork without replacing content ID/title. Both art types use Steam CDN header/library_hero templates; these values are static source assumptions, not EA catalog resolution (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:22-58,202-219`). All parsing exceptions return null silently. No HTTP or ownership query occurs. Registry helper returns null/empty on non-Windows, but the scanner itself is not OS-gated (`src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:239-242`; `src/PenguinLauncher/Helpers/RegistryHelper.cs:14-25,69-79`).

## 6. RiotGameScanner.cs — implemented filesystem logic vs unused declarations

The registry constants `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Riot Game league_of_legends.live` and `HKCU\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Riot Game Client` are **unused**. Despite overview text, scanner discovery does not read them. KnownProducts also declares ExeName (`VALORANT.exe`, `LeagueClient.exe`, `LoR.exe`) but only deconstructs it; no executable check uses it (`src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:6-8,14-36,186-203`).

Gate accepts existing `<LocalApplicationData>/Riot Games/Riot Client`, `C:\Riot Games\Riot Client`, or `E:\Riot Games\Riot Client`, or any ready fixed drive with `<drive>/Riot Games`. It does not consider `<CommonApplicationData>/Riot Games/RiotClientInstalls.json` by itself (`src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:39-41,163-179,210-216`).

Stage 1 reads `<CommonApplicationData>/Riot Games/RiotClientInstalls.json`; if root has `associated_client`, enumerates its object property **names** as product install paths, ignoring property values. Path is slash-normalized/lowercased and substring-tested against `valorant`, `league_of_legends`, `lor`. A match creates `riot_<key>`, display Name/art from the static table, InstallPath equal to the original property name, PlatformGameId key, `riotclient://launch/<key>`, true status, empty account IDs. It does not check that a path exists or is a directory and can accept an executable path. Broad substring `lor` is particularly susceptible to incidental matches; normal spaced `League of Legends` need not match underscore key (`src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:49-76,182-203`). JsonDocument is not disposed.

Stage 2 walks ready fixed drive root `Riot Games` and checks only these directories: VALORANT (prefer its `live` child), League of Legends, Legends of Runeterra. Existing directories create `riot_valorant`, `riot_league_of_legends`, `riot_lor`, true status, matching platform keys and `riotclient://launch/...` URIs. First ID wins; an earlier manifest guess with a stale/non-directory path is not repaired (`src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:80-151`).

Cover/hero are source Contentstack URLs for Valorant and League, a Runeterra cover with **empty-string** hero (not null). No title network or ownership lookup is made; the orchestrator later associates all available Riot accounts (`src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:17-36`; `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:103-115`). Manifest errors fall through to drive scanning; errors within one drive's product checks are swallowed; drive enumeration/gate exceptions can escape. No OS guard exists in this scanner (`src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:73-76,81-83,154-156,210-216`).

## 7. LinuxDesktopScanner.cs — desktop entries and exec://

Both gate and scan check `OperatingSystem.IsLinux`; non-Linux scan is empty. Recursively reads `*.desktop` under, in order:

1. `/usr/share/applications`
2. `/usr/local/share/applications`
3. `~/.local/share/applications`
4. `/var/lib/flatpak/exports/share/applications`
5. `~/.local/share/flatpak/exports/share/applications`

An unreadable enumeration skips that root (`src/PenguinLauncher/Services/GameScanner/LinuxDesktopScanner.cs:15-48`). XDG_DATA_HOME/XDG_DATA_DIRS are not consulted.

Parser only reads `[Desktop Entry]`, trims lines/key/value, ignores blank/# lines, splits at first `=`, and case-insensitively overwrites duplicate keys. It does not interpret localized Name entries, value escapes, list semantics, or executable field grammar. Requires Type Application, excludes only NoDisplay=true, and classifies games when Categories **contains substring** Game or full file path contains heroic/lutris/bottles. It does not check Hidden, TryExec, OnlyShowIn, NotShowIn, Terminal, or actual executable presence (`src/PenguinLauncher/Services/GameScanner/LinuxDesktopScanner.cs:55-79,119-146`).

Requires nonblank Name. Deduplicates case-insensitively by **display name**, with system entries visited before user entries; user override priority/desktop-ID precedence is not implemented. Different IDs with equal names collapse, whereas same basename with different names can produce duplicate IDs later merged by the orchestrator (`src/PenguinLauncher/Services/GameScanner/LinuxDesktopScanner.cs:26-35,81-96`).

Reads Exec, Path, Icon, but ignores Icon. `CleanExecCommand` removes `%[fFuUdDnNickv]` field codes via regex and trims; this is lossy text substitution, not desktop Exec parsing. Game ID `linux_<lowercase basename with spaces changed to underscores>`, PlatformGameId original basename, InstallPath is Path or the `.desktop` **file** itself, URI `exec://<cleaned command>` if nonempty, otherwise null; cover/hero null, owners empty, and model-default installed true. Whitespace-only Path can persist as empty string since null coalescing alone is used (`src/PenguinLauncher/Services/GameScanner/LinuxDesktopScanner.cs:87-107,149-153`; `src/PenguinLauncher/Models/Game.cs:12`).

Launch helper executes exec:// with `/bin/sh -c` on Linux, turning desktop-entry commands into shell programs; it does not pass the desktop Path as WorkingDirectory, honor Terminal, or validate executable choice. Shell metacharacters are not removed/allowlisted. Direct launch fallback only looks for Windows `*.exe` in a directory, so desktop entries without valid Exec commonly have no useful fallback (`src/PenguinLauncher/Helpers/ProcessHelper.cs:78-103`; `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:173-189,222-239`). Individual file errors are swallowed (`src/PenguinLauncher/Services/GameScanner/LinuxDesktopScanner.cs:109-112`).

## 8. GameScannerService.cs — scheduling, merge, mappings, cache replacement

### Scheduling and failure behavior

`ScanAllAsync` builds `_scanners.Where(IsInstalled).Select(async ...)` and awaits Task.WhenAll. Only scanner.ScanAsync and per-scanner logs are inside the catch. **IsInstalled is outside the catch**, so gate failure can abort the scan instead of producing a platform-empty result (`src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:36-54`). These are concurrent async operations, not explicitly one worker thread per scanner: significant synchronous filesystem/regex work before the first incomplete await can serialize/block enumeration (`src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:38-54`; `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:65-122`). There is no service-wide scan lock, cancellation, debounce, or in-flight sharing.

Scanner-level caught exceptions return empty lists. The final persisted library replaces all games regardless of whether some platform scan failed, so a transient platform failure can remove its previously saved library. Old games/owners/art are not carried forward; only the separate GameAccountMappings dictionary survives (`src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:47-50,86-90,132-135`).

### Duplicate merge

Case-insensitive game-ID dictionary; initial fields come from the first record in input scanner/result order. For a duplicate: account IDs union case-insensitively; installed is OR; first nonempty InstallPath/LaunchUri wins; first **non-null** cover/background wins (empty strings count as present). First record's Name, Platform, PlatformGameId are retained. This can combine installed=true from a later record with a stale/nonmatching earlier path; no canonical identity, entitlement, or best-install-location selection exists (`src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:55-83`). Registration order establishes scanner order rather than completion time (`src/PenguinLauncher/Program.cs:69-73`).

### Account refresh and association

After scanning, load state, retain its mappings reference, enumerate available accounts and replace state.Accounts. AccountSwapperService reads platforms sequentially, catches individual failures, returns concatenated account results with no dedupe. A platform error can therefore make its account list disappear from the new state (`src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:87-90`; `src/PenguinLauncher/Services/AccountSwapper/AccountSwapperService.cs:39-54`). Discovery can itself mutate/save state as described in section 1, and its repeated storage loads may replace the storage service's `_state` while ScanAllAsync still holds an older local state reference.

For every game:

- Persisted mapping exact-key lookup → append mapped ID if not already present case-insensitively. It does **not replace** detected owners, validate account existence/platform, or create/repair mapping.
- Every non-Steam platform, including LinuxNative, gets **all** available accounts with matching Platform. Thus Epic OC per-account ownership does not remain restrictive: all saved Epic accounts attach to all Epic titles.
- Steam gets active Steam account, otherwise first Steam account, **only if owner list is empty**. Unknown/stale detected owners prevent this fallback even when none match available accounts.

Evidence: `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:92-129`. AppState mapping dictionary has default case-sensitive keys, unlike scan deduplication/account-membership checks (`src/PenguinLauncher/Models/AppState.cs:10`).

Persisted result replaces state.Games, sets LastScan to DateTime.UtcNow, and saves. GetGamesAsync returns nonempty saved games without checking date, installation paths, account changes, metadata completion, or scanner availability. Empty cached libraries rescan on every request. Concurrent GET/POST scans can independently run and overwrite each other (`src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:132-152`). Mapping changes do not immediately mutate AssociatedAccountIds; mapping affects launch directly and game associations on rescan (`src/PenguinLauncher/Endpoints/AccountEndpoints.cs:45-55`; `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:113-116`).

## 9. JsonStorageService.cs — exact persistence and concurrency semantics

### Location, schema, defaults

Static path `<ApplicationData>/PenguinLauncher/state.json`. JSON is indented, camelCase for property names, string enums via JsonStringEnumConverter. No schema version/migration, PropertyNameCaseInsensitive flag, custom dictionary comparer restoration, explicit nullable validation, backup/encryption, or injected root exists (`src/PenguinLauncher/Services/Storage/JsonStorageService.cs:11-25`). AppState defaults: empty Games, empty Accounts, empty ordinary Dictionary GameAccountMappings, LastScan DateTime.MinValue (`src/PenguinLauncher/Models/AppState.cs:6-11`). These persist game launch targets, metadata URLs, account information including optional session-backup paths; this class does not itself encrypt anything (`src/PenguinLauncher/Models/Game.cs:3-18`; `src/PenguinLauncher/Models/Account.cs:3-19`).

### Load

Acquire per-instance SemaphoreSlim(1,1); if file exists read all asynchronously, deserialize to `_state` or new AppState for JSON null; return **the mutable state object itself**, release lock in finally. File absence returns existing in-memory `_state`, not a fresh default every time. Every existing-file load rereads disk and may replace object identity. Invalid/truncated JSON, incompatible enum/types, access failures, and I/O failures propagate; no catch/recovery/quarantine. Explicit null members from otherwise valid JSON are not normalized, so downstream list/dictionary calls can fail (`src/PenguinLauncher/Services/Storage/JsonStorageService.cs:27-43`; `src/PenguinLauncher/Models/AppState.cs:8-11`).

### Save and mutation

Acquire same per-instance lock; if supplied, assign `_state=state` **before** directory creation/serialization/write; create directory; serialize current object; File.WriteAllTextAsync overwrites target; release in finally. `SaveAsync()` without argument writes current `_state`, and `State` exposes it without acquiring the semaphore (`src/PenguinLauncher/Services/Storage/JsonStorageService.cs:45-61`). A failed write can leave memory updated while disk is old, incomplete, or truncated.

The lock serializes an individual load/save call on one service instance. It does **not** serialize the caller's load→mutate→save transaction, prevent mutation of a returned object during serialization, provide cross-instance/process locking, or supply atomic replace. Separate callers can load independent snapshots, mutate outside lock, and last-save wins. Example: `/accounts/map` loads, updates dictionary, saves; a simultaneous scan loads separately and later saves older mappings/new games, potentially dropping the map. Multi-instance processes can read during a truncate/write and encounter corrupted JSON (`src/PenguinLauncher/Services/Storage/JsonStorageService.cs:29-41,47-61`; `src/PenguinLauncher/Endpoints/AccountEndpoints.cs:52-54`; `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:87-90,133-135`). These are static risk deductions; they were not exercised against user state.

## 10. LaunchManagerService.cs — preflight, target selection, install/process semantics

### Preflight is account-choice-only

Load state; exact `g.Id == gameId` lookup; if absent, ask GetGamesAsync and exact lookup again. A nonempty stale cache is returned by GetGamesAsync, so missing requested IDs do **not** force a rescan. Unknown game returns null/no conflict rather than a not-found distinction (`src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:40-49`; `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:143-152`).

Any mapping-key presence suppresses conflict without validating mapped account, account platform, or membership. Otherwise, only when stored AssociatedAccountIds.Count >1 does it enumerate all accounts, filter IDs case-insensitively, and return ConflictInfo when matching records count >1. It does not filter account Platform or dedupe IDs. It checks no installation state, executable/path/protocol readiness, login readiness, or running-game conflict. Preflight has no reservation/lock and may write through account enumeration (`src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:51-71`; `src/PenguinLauncher/Services/AccountSwapper/AccountSwapperService.cs:39-54`). Endpoint says `{hasConflict:false}` for null and rejects blank IDs only (`src/PenguinLauncher/Endpoints/LaunchEndpoints.cs:16-30`).

### Launch lookup and account precedence

Entire LaunchGameAsync is in try/catch. Load state and exact game lookup; same cache-aware fallback; unknown returns LaunchResult(false, `Game not found: <id>`, false). It enumerates all accounts then gets the swapper for game.Platform and its active account **before selecting target** (`src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:82-107`).

Target precedence is mutually exclusive:

1. Nonempty request.AccountId → first exact-case matching allAccounts.Id.
2. Else mapping for game ID → first exact-case account ID match.
3. Else if game has associated IDs → case-insensitive membership candidates. More than one candidate record returns failure requiring user choice; exactly one becomes target; zero leaves target null.

Evidence: `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:109-133`. Explicit/mapped invalid IDs leave target null and **do not fall back to owners or fail validation**. Cross-platform or non-owner explicit targets are not rejected; selected account is forwarded to the game's swapper, not its own platform's swapper. Case behavior is inconsistent with scan dedupe/membership. Explicit request account does not save a mapping, and mapping existence can suppress a modal even when unusable.

### Swap decision and timing

Swap only when both target and game-platform swapper exist and active account is null or its ID differs case-insensitively. Calls SwapAccountAsync(game.Platform,target), returns failure if false, sets swapped=true if true, then waits a fixed **2,500 ms**. No readiness polling, ownership confirmation, authentication guarantee, transactional rollback, cancellation, or per-platform/global launch lock exists (`src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:135-157`; `src/PenguinLauncher/Services/AccountSwapper/AccountSwapperService.cs:22-36`). LinuxNative with no swapper can launch without account handling. Actual session modifications are delegated to the platform swappers, outside the assigned full-read set.

### Launch selection order

1. Riot: locate first existing `RiotClientServices.exe` in `C:\Riot Games\Riot Client`, `E:\Riot Games\Riot Client`, `<LocalApplicationData>/Riot Games/Riot Client`; with nonempty PlatformGameId, call ProcessHelper.Launch with `--launch-product=<id> --launch-patchline=live`. It does not read associated_client values/registry or scan other drives, so Riot discovery's arbitrary-drive support exceeds launch-client lookup support (`src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:162-170,207-216`). Arguments are string-interpolated without token-level allowlist/ArgumentList construction.
2. If not launched, nonempty LaunchUri not starting `riotclient://` case-insensitively → ProcessHelper.LaunchUri. Riot synthetic protocols are intentionally excluded. This accepts any other URI/scheme from persisted Game data, not just the scanner-generated schemes (`src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:173-179`).
3. If still not launched and nonempty InstallPath → FindGameExecutable → ProcessHelper.Launch. Top-level `*.exe` only; does not treat InstallPath as an executable file. A single .exe is accepted **before** any skip filter. With multiple exes, skip filenames containing unins/crash/report/setup/install/redist/update and take first filtered, otherwise first unfiltered. Thus installer-only directories can launch installers; game main executable in nested directories is missed; enumeration order determines ambiguous choices (`src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:181-189,222-244`).

IsInstalled is never consulted. Steam uninstalled game's stored steam://install URI launches installation; stale installed manifests still attempt rungameid. Epic uninstalled records retain action=launch and are not converted to an explicit install action. EA paths/content guesses may launch an unvalidated origin handler; Riot's fallback can bypass the intended client/anti-cheat startup by choosing an arbitrary top-level exe. These are consequences of the above dispatch rules and scanner values, not claims of actual third-party handler behavior (`src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:147-156`; `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:229-256`; `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:222-237`; `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:159-191`).

### Process success, shell execution, and errors

ProcessHelper.Launch builds ProcessStartInfo with FileName, Arguments, UseShellExecute=true by default and no WorkingDirectory/environment override; Process.Start exceptions return null. URI helper uses shell-based exec:// commands (`cmd.exe /c` on Windows, `/bin/sh -c` with quoted-string escaping on other OSes), `xdg-open "<uri>"` on Linux, or UseShellExecute=true on other OSes. No process wait, exit-code test, game-window/process detection, protocol registration check, timeout, or disposal is performed (`src/PenguinLauncher/Helpers/ProcessHelper.cs:57-127`). Linux .desktop exec commands are therefore a shell-execution trust boundary. Stored state/desktop entries should not be treated as harmless metadata.

Launch reports true solely when a helper returns a non-null Process. That can be a shell, xdg-open, client, or installer rather than the game. A successfully handed-off shell URI can also return null and trigger an executable fallback, so launch success/failure is not authoritative gameplay detection and duplicate dispatch is a risk. Normal final failure preserves swapped flag; the outer exception result always says AccountSwapped=false, even if an earlier swap succeeded before a later exception (`src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:168-178,188-203`). Endpoint returns HTTP 200 for Success, 422 for false, and validates only request/nonblank GameId (`src/PenguinLauncher/Endpoints/LaunchEndpoints.cs:38-52`).

## 11. Cross-cutting hazards and design limits

| Finding | Consequence / boundary | Source evidence |
|---|---|---|
| Local ticket keys are not cryptographic validation | Ownership claims in comments exceed actual checks; local content can manufacture ownership candidates | `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:209-239` |
| Ownership history and installation are heuristics | App history need not imply license; manifest/desktop/folder presence need not imply runnable game | `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:392-404,533-539`; `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:129-155`; `src/PenguinLauncher/Services/GameScanner/LinuxDesktopScanner.cs:95-107` |
| Hidden-account filters can be undone | Scanner first-account fallback and orchestrator empty-owner fallback can reattach hidden games | `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:554-580`; `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:116-126` |
| Non-Steam platform-wide account enrichment | Per-Epic-account cache ownership expands to every available Epic profile, creating unnecessary choices | `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:103-115` |
| Account discovery has persistence/session-backup side effects | Scan/preflight/launch are not safe read-only diagnostics | `src/PenguinLauncher/Services/AccountSwapper/EpicAccountSwapper.cs:64-66`; `src/PenguinLauncher/Services/AccountSwapper/EAAccountSwapper.cs:67-69`; `src/PenguinLauncher/Services/AccountSwapper/RiotAccountSwapper.cs:74-76` |
| Gate exceptions sit outside scanner catch | A drive/availability-gate error can abort whole scan | `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:36-50` |
| Per-scanner failure means empty platform and full replacement | A transient scan error can erase cached platform games/accounts | `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:47-50,89-90,133-135` |
| Cache has no freshness policy | Removed installs/new titles/account changes/background-resolved names do not naturally refresh a nonempty library | `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:143-152` |
| Mutable state + independent load/save calls | Lost updates, shared-list mutation races, and cross-process file truncation/corruption risks | `src/PenguinLauncher/Services/Storage/JsonStorageService.cs:27-61` |
| Invalid or cross-platform launch accounts accepted | Mapping/preflight suppression does not prove usable/appropriate target; null target can still launch active session | `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:51-55,109-139` |
| Concurrent launches/scans not serialized | Sessions, swaps, saved state, metadata writes, and launch dispatch may interleave | `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:34-54`; `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:82-157`; `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:193-236` |
| exec:// passes source-controlled commands to a shell | Shell semantics/trust differ from desktop Exec semantics; WorkingDirectory/Terminal lost | `src/PenguinLauncher/Services/GameScanner/LinuxDesktopScanner.cs:87-100`; `src/PenguinLauncher/Helpers/ProcessHelper.cs:82-103` |
| Process object != confirmed gameplay | Can report success for installers/helpers, or attempt fallback after valid URI handoff | `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:168-198` |
| Catch-after-swap resets reporting | Unexpected later error can falsely report AccountSwapped=false | `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:152-155,200-203` |

These are source-derived findings; severity depends on whether local state and desktop/manifests are attacker-controlled, how callers serialize operations, and third-party client behavior. This inspection did not probe live user files, credentials, registry values, installed games, network catalogs, or protocol registration, and did not run application tests. Per-file coverage limitations are empty because all assigned source text was available and fully read, not because runtime behavior was verified.

## 12. Literal source catalogs

### Literal HTTP/HTTPS URLs and templates

All occurrences in assigned source are listed, including repeated templates. Narrative placeholders correspond to the literal C# interpolation forms below; no URLs were fetched.

| Source | Literal URL/template |
|---|---|
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:26` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1172470/header.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:27` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1172470/library_hero.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:31` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1238840/header.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:32` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1238840/library_hero.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:36` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1238810/header.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:37` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1238810/library_hero.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:41` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1238860/header.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:42` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1238860/library_hero.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:46` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1237970/header.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:47` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1237970/library_hero.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:51` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1222670/header.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:52` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1222670/library_hero.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:56` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1172380/header.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EAGameScanner.cs:57` | `https://cdn.cloudflare.steamstatic.com/steam/apps/1172380/library_hero.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:25` | `https://cdn1.epicgames.com/offer/fn/Blade_2560x1440_2560x1440-95837f8d3249c3715737d0c514234d3f` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:26` | `https://cdn2.unrealengine.com/14br-consoles-1920x1080-wlogo-1920x1080-432974386.jpg` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:30` | `https://cdn1.epicgames.com/offer/9773aa1aa54f4f7b80e44bef049cb812/EGS_RocketLeague_PsyonixLLC_S2_1200x1600-b6c8a74e5318bbca28f921d28ab5ebdd` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:31` | `https://cdn1.epicgames.com/offer/9773aa1aa54f4f7b80e44bef049cb812/EGS_RocketLeague_PsyonixLLC_S1_2560x1440-8b1fc7d2c3dfb871c5643dc3d6118d3d` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:35` | `https://cdn1.epicgames.com/offer/50118b7f95cf450a88b5066928eeb020/EGS_FallGuys_Mediatonic_S1_1200x1600-cf772e2cf54e0bcf0a28f7fb74bcfe6e` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:36` | `https://cdn1.epicgames.com/offer/50118b7f95cf450a88b5066928eeb020/EGS_FallGuys_Mediatonic_S2_2560x1440-10115024765d14dfb0ca0e58f2762a4d` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:40` | `https://cdn1.epicgames.com/offer/0584dacc01364657940ee28ea430417e/EGS_GrandTheftAutoVPremiumEdition_RockstarGames_S2_1200x1600-382dd360cacb327b2b01712a4dfb7c25` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:41` | `https://cdn1.epicgames.com/offer/0584dacc01364657940ee28ea430417e/EGS_GrandTheftAutoVPremiumEdition_RockstarGames_S1_2560x1440-67eb7312e4be5b69e5b85a3a41b53fbe` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:45` | `https://cdn1.epicgames.com/offer/879b0d8776ab46a59c129994b79b8a8b/EGS_GenshinImpact_miHoYo_S2_1200x1600-b08e2f07fec9be62ef5e59ff7b5bb48e` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:46` | `https://cdn1.epicgames.com/offer/879b0d8776ab46a59c129994b79b8a8b/EGS_GenshinImpact_miHoYo_S1_2560x1440-5f252cfb94e339ca9ca3b5dca6585ea1` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:50` | `https://cdn2.unrealengine.com/ue-logotype-2023-vertical-white-1686x2048-b30f2a93dd6a.png` |
| `src/PenguinLauncher/Services/GameScanner/EpicGameScanner.cs:51` | `https://cdn2.unrealengine.com/ue-5-4-release-notes-banner-1920x1080-602958448.jpg` |
| `src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:21` | `https://images.contentstack.io/v3/assets/bltb6530b271fddd0b1/blt500eed3e50d63e9c/valorant_logo.png` |
| `src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:22` | `https://images.contentstack.io/v3/assets/bltb6530b271fddd0b1/blt0da71c77f0a827ea/64b58e70a9e70114f77c385b/VALORANT_Jett_Red_1920x1080.jpg` |
| `src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:27` | `https://images.contentstack.io/v3/assets/blt731acb42bb3d1659/blt9a1e60f0f0309dcf/lol_logo.png` |
| `src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:28` | `https://images.contentstack.io/v3/assets/blt731acb42bb3d1659/bltd1d428bf1cb0b4fa/5db0969d2dc53971c22119eb/Riot_Games_League_of_Legends_Wallpaper.jpg` |
| `src/PenguinLauncher/Services/GameScanner/RiotGameScanner.cs:33` | `https://images.contentstack.io/v3/assets/blt0eb2a298ac3101fa/blt9ff62e519277d337/5d9f7f457788b9393a525fbc/LoR_Logo_Vertical_Color_RGB.png` |
| `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:144` | `https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/header.jpg` |
| `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:145` | `https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_hero.jpg` |
| `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:542` | `https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/header.jpg` |
| `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:543` | `https://cdn.cloudflare.steamstatic.com/steam/apps/{appId}/library_hero.jpg` |
| `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:209` | `https://store.steampowered.com/api/appdetails?appids={id}&filters=basic` |

### Complete KnownTitles seed table

| App ID | Literal title | Evidence |
|---|---|---|
| `10` | Counter-Strike | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:25` |
| `20` | Team Fortress Classic | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:26` |
| `30` | Day of Defeat | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:27` |
| `40` | Deathmatch Classic | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:28` |
| `50` | Half-Life: Opposing Force | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:29` |
| `60` | Ricochet | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:30` |
| `70` | Half-Life | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:31` |
| `80` | Counter-Strike: Condition Zero | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:32` |
| `100` | Counter-Strike: Condition Zero Deleted Scenes | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:33` |
| `130` | Half-Life: Blue Shift | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:34` |
| `220` | Half-Life 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:35` |
| `240` | Counter-Strike: Source | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:36` |
| `280` | Half-Life: Source | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:37` |
| `300` | Day of Defeat: Source | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:38` |
| `320` | Half-Life 2: Deathmatch | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:39` |
| `340` | Half-Life 2: Lost Coast | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:40` |
| `360` | Half-Life Deathmatch: Source | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:41` |
| `380` | Half-Life 2: Episode One | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:42` |
| `400` | Portal | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:43` |
| `420` | Half-Life 2: Episode Two | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:44` |
| `440` | Team Fortress 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:45` |
| `480` | Spacewar | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:46` |
| `500` | Left 4 Dead | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:47` |
| `550` | Left 4 Dead 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:48` |
| `570` | Dota 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:49` |
| `620` | Portal 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:50` |
| `630` | Alien Swarm | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:51` |
| `730` | Counter-Strike 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:52` |
| `1002` | Rag Doll Kung Fu | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:53` |
| `1250` | Killing Floor | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:54` |
| `1500` | Darwinia | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:55` |
| `1510` | Uplink | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:56` |
| `1520` | DEFCON | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:57` |
| `1530` | Multiwinia | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:58` |
| `4000` | Garry's Mod | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:59` |
| `8930` | Sid Meier's Civilization V | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:60` |
| `271590` | Grand Theft Auto V | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:61` |
| `252490` | Rust | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:62` |
| `292030` | The Witcher 3: Wild Hunt | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:63` |
| `359550` | Tom Clancy's Rainbow Six Siege | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:64` |
| `381210` | Dead by Daylight | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:65` |
| `413150` | Stardew Valley | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:66` |
| `431960` | Wallpaper Engine | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:67` |
| `470220` | BattleBit Remastered | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:68` |
| `578080` | PUBG: BATTLEGROUNDS | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:69` |
| `105600` | Terraria | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:70` |
| `108600` | Project Zomboid | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:71` |
| `1091500` | Cyberpunk 2077 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:72` |
| `1172470` | Apex Legends | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:73` |
| `1245620` | ELDEN RING | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:74` |
| `1238860` | Battlefield 2042 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:75` |
| `1874880` | Ready or Not | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:76` |
| `2807960` | Battlefield 6 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:77` |
| `3419430` | Bongo Cat | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:78` |
| `236390` | War Thunder | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:79` |
| `218620` | PAYDAY 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:80` |
| `304930` | Unturned | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:81` |
| `377160` | Fallout 4 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:82` |
| `489830` | The Elder Scrolls V: Skyrim Special Edition | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:83` |
| `553850` | HELLDIVERS 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:84` |
| `1086940` | Baldur's Gate 3 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:85` |
| `1623730` | Palworld | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:86` |
| `2358720` | Black Myth: Wukong | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:87` |
| `582010` | Monster Hunter: World | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:88` |
| `1085660` | Destiny 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:89` |
| `1966720` | Lethal Company | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:90` |
| `739630` | Phasmophobia | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:91` |
| `945360` | Among Us | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:92` |
| `346110` | ARK: Survival Evolved | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:93` |
| `526870` | Satisfactory | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:94` |
| `427520` | Factorio | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:95` |
| `264710` | Subnautica | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:96` |
| `1172620` | Sea of Thieves | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:97` |
| `548430` | Deep Rock Galactic | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:98` |
| `294100` | RimWorld | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:99` |
| `394360` | Hearts of Iron IV | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:100` |
| `1158310` | Crusader Kings III | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:101` |
| `227300` | Euro Truck Simulator 2 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:102` |
| `284160` | BeamNG.drive | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:103` |
| `1551360` | Forza Horizon 5 | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:104` |
| `242760` | The Forest | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:105` |
| `1326470` | Sons of the Forest | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:106` |
| `322330` | Don't Starve Together | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:107` |
| `251570` | 7 Days to Die | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:108` |
| `367520` | Hollow Knight | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:109` |
| `1145360` | Hades | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:110` |
| `1145350` | Hades II | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:111` |
| `1363080` | Manor Lords | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:112` |
| `230410` | Warframe | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:113` |
| `238960` | Path of Exile | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:114` |
| `1172380` | STAR WARS Jedi: Fallen Order | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:115` |
| `1774580` | STAR WARS Jedi: Survivor | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:116` |
| `1063730` | New World | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:117` |
| `1426210` | It Takes Two | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:118` |
| `976730` | Halo: The Master Chief Collection | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:119` |
| `1240440` | Halo Infinite | `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:120` |

