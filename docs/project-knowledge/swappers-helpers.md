# Account swappers and helpers — implementation reference

## Scope and evidence discipline

Repository: `C:/Users/Yzn/Desktop/project/PengiunL-PL`. Inventory snapshot: `inventory.json`, captured `2026-10-14T09:03:54.333186+03:00`, recorded HEAD `c0c2de3e173683822e872d1e18315db8d00d437f`.

All 9 files assigned `swappers-helpers` were read completely, including comments and private helpers: 1,909 lines, 65,911 bytes. Every file's SHA-256 matched the inventory during inspection. This is static inspection, not a vendor compatibility certification. No launcher/application execution, process termination, vendor file or registry mutation, or project edits were performed. Runtime vendor login acceptance, token validity, OS path resolution, and filesystem/service permissions were not tested. The coverage JSON's empty `limitations` arrays mean no missing portions of the assigned reads; these task-wide runtime limits still apply. Storage internals, account model defaults, endpoint validation, registration order, scanners, and launch-manager policy belong to other assignments and are not inferred here.

Source aliases used for compact line references below:

| Alias | Exact repository-relative path | Fully read lines |
|---|---|---:|
| Process | `src/PenguinLauncher/Helpers/ProcessHelper.cs` | 1–128 |
| Registry | `src/PenguinLauncher/Helpers/RegistryHelper.cs` | 1–118 |
| VDF | `src/PenguinLauncher/Helpers/VdfParser.cs` | 1–129 |
| Interface | `src/PenguinLauncher/Services/AccountSwapper/IAccountSwapper.cs` | 1–16 |
| Coordinator | `src/PenguinLauncher/Services/AccountSwapper/AccountSwapperService.cs` | 1–87 |
| Steam | `src/PenguinLauncher/Services/AccountSwapper/SteamAccountSwapper.cs` | 1–345 |
| Epic | `src/PenguinLauncher/Services/AccountSwapper/EpicAccountSwapper.cs` | 1–385 |
| Riot | `src/PenguinLauncher/Services/AccountSwapper/RiotAccountSwapper.cs` | 1–335 |
| EA | `src/PenguinLauncher/Services/AccountSwapper/EAAccountSwapper.cs` | 1–366 |

References such as `Steam:118–219` resolve to that exact file and line range. The companion coverage array carries full `path:line` references.

## 1. Interface, routing, and shared semantics

### Contract

`IAccountSwapper` exposes platform identification plus swap, get-active, list-available, backup-current, add, remove, capture-active with optional custom display name, and logout. Backup returns only `Task`, not an outcome. Swap/add/remove/logout return `Task<bool>`; get-active/capture can return null. There are no cancellation tokens, detailed operation results, rollback interfaces, or token-verification hooks in this contract. (`Interface:5–16`.)

### Coordinator

- Constructor stores an `IEnumerable<IAccountSwapper>` and logger. `GetSwapper` chooses the first matching `Platform`; duplicate registrations are not rejected. Platform-routed swap/add/capture/logout simply await the selected implementation. Missing swapper yields false for swap/add/logout or null for capture; only swap logs the missing registration. The supplied `Account.Platform` is not checked against the requested platform here. (`Coordinator:11–37,57–62,74–86`.)
- `GetAllAccountsAsync` iterates swappers sequentially, appends all results without sorting/deduplication, catches/logs each implementation's exception, and continues. Because several platform lists initialize state and backup files, this ostensibly read-like aggregate can mutate local/vendor-session backup state when used in normal application execution. (`Coordinator:39–55`; platform discovery sections below.)
- Remove receives only a string ID, calls implementations sequentially, and stops on the first true. It does not route by platform or catch exceptions. A false result can already have involved a Steam VDF attempt; a thrown error aborts later implementations. Registration order is external to this assignment. (`Coordinator:64–72`; `Steam:237–275`.)
- Apart from list aggregation, exceptions bubble through the coordinator. It does not lock operations, serialize independent requests, validate account identity, or perform any readback of vendor session state. (`Coordinator:22–86`.)

### Persisted account records

Within these files, `Id` is the local record/backup key; `PlatformUserId` is either a parsed vendor identifier or a synthetic profile ID; `DisplayName` is a label, not consistently the login name; `IsActive` is generally a persisted intent flag. Epic, Riot, and EA do not revalidate those flags against a running vendor session. Steam recomputes flags for VDF-discovered records from a registry string, but preserves stored flags on fallback/state-only records. A true swap result is therefore not proof that the vendor accepted the requested identity. (`Steam:35–109`; `Epic:34–74`; `Riot:43–83`; `EA:37–76`.)

All add methods load/modify/save state and return true if those calls complete; they do not capture vendor files or enforce a single active record. Epic/Riot/EA delete any existing record with the same ID regardless of platform. Steam deletes the same ID globally, or a Steam record with equal `PlatformUserId`. None validates the incoming account's platform/ID/display label. (`Steam:228–235`; `Epic:182–189`; `Riot:229–236`; `EA:183–190`.)

## 2. Steam

### Paths and identification

Install discovery reads `HKLM\SOFTWARE\Valve\Steam` value `InstallPath`, then via null-coalescing `HKLM\SOFTWARE\WOW6432Node\Valve\Steam` `InstallPath`. A non-null but nonexistent first registry path prevents trying the second registry value, then falls through to directory probes `C:\Program Files (x86)\Steam`, `C:\Program Files\Steam`. Only directory existence is required. Active/config registry path is `HKCU\SOFTWARE\Valve\Steam`. Vendor file is `<steamPath>/config/loginusers.vdf`; restart target is `<steamPath>/steam.exe`. There is no Steam backup directory. (`Steam:21,330–344,59,191–196,221–226`.)

### Discovery

1. Resolve install path, load state, select Steam records. Return those records unchanged if install path or VDF is absent.
2. Parse VDF with the project's lossy minimal parser; if no `users` node, return state records.
3. For each child keyed by Steam ID, read `AccountName` (default `Unknown`), `PersonaName` (default AccountName), and registry `AutoLoginUser` (default empty). Active means nonempty registry string equals AccountName or Steam ID, case-insensitively. VDF `MostRecent` and `RememberPassword` are not read for active detection.
4. Reuse a stored display label when a Steam state record matches exact `PlatformUserId == steamId` or `Id == steam_<steamId>`; otherwise use persona. Emit ID `steam_<steamId>`, platform user ID equal to raw Steam ID. Append state records whose exact IDs were not emitted; this can retain noncanonical duplicates or stale active flags.
5. Parse/read errors log and return only state records. Storage load occurs before the VDF try/catch and can propagate. (`Steam:51–109`.)

`GetActiveAccountAsync` first requires nonempty registry AutoLoginUser, then searches discovered accounts by exact platform user ID, case-insensitive DisplayName, or case-insensitive local ID. The discovery stage knew AccountName, but the constructed account does not carry it. Typical registry login-name versus Steam-ID/persona mismatch can therefore produce null even when discovery correctly marked an account `IsActive=true`; get-active does not check that flag. (`Steam:35–45,74–90`.)

### Switch

1. Resolve install path; null logs error/returns false without stopping Steam.
2. Kill all `steam` instances/tree; timeout false only logs a warning and switching proceeds. Wait 1,500 ms.
3. If VDF exists, parse; if `users` exists, loop its entries. Match exact raw Steam ID to `account.PlatformUserId` or exact prefixed local ID to `account.Id`. For each matching entry set `MostRecent=1` and `RememberPassword=1`; for others set `MostRecent=0`. Write the entire serialized tree back to the original path, directly, without a backup/temp replace. If an AccountName was found, set registry `AutoLoginUser` to it and DWORD `RememberPassword=1`; ignore both helper booleans. VDF operation exception logs/returns false, leaving Steam stopped and any earlier writes unreverted.
4. If `steam.exe` exists, launch with `-silent`; ignore launch return. Missing executable is not failure. No URI fallback.
5. Load state, set each Steam record active when exact ID or exact PlatformUserId matches the requested record, save. This stage is caught as warning and does not change final true.
6. Return true. Missing VDF, missing `users`, no matching target, failed registry writes, missing executable, failed launch, and failed state persistence can all coexist with true. A missing target still clears every other VDF `MostRecent` if users were present. (`Steam:118–219`.)

### Backup, capture, add, remove, logout

- Backup is a no-op completed task; the comment treats VDF as source of truth, not an actual saved snapshot. No rollback copy is made before VDF modification. (`Steam:221–226`.)
- Capture reads registry AutoLoginUser and lists accounts, searches exact PlatformUserId or case-insensitive DisplayName (unlike get-active, no ID comparison), otherwise selects the first available account. It does not select by `IsActive` or VDF MostRecent. Null only if there are no candidates. A non-whitespace custom display name is preserved as supplied; otherwise retain target label. Set target active and call add. Other existing Steam active flags are not cleared, so capture can persist multiple active records or capture the wrong user. (`Steam:277–305`.)
- Add replaces same global ID or Steam-equal PlatformUserId, adds supplied record, saves. It does not add a corresponding VDF login entry. A manually added account can be listed but unable to select an actual login. (`Steam:228–235`.)
- Remove deletes matching Steam ID from loaded state, independently attempts VDF removal even if no state record matched. Raw VDF key is account ID minus case-sensitive leading `steam_`, or unchanged string. VDF child lookup itself is case-insensitive. If entry exists, remove/serialize/write and increment removed count. VDF failure is only a warning. Save state and return true when either state or VDF removed anything; otherwise false. It does not stop Steam, clear AutoLoginUser, adjust MostRecent, or verify active session. A state removal may succeed while VDF removal fails (account later reappears); VDF removal may succeed before state save throws. (`Steam:237–275`.)
- Logout kills `steam`, ignores kill outcome, waits 1,000 ms, writes empty AutoLoginUser and DWORD RememberPassword=0 ignoring results, clears all stored Steam active flags and saves, returns true. Does not edit VDF flags/delete sessions/backup current login/restart the client. (`Steam:307–328`.)

### OS limits

Steam swapping has no native Linux install discovery, Linux Steam executable launch, or Linux active-account mechanism. Registry helper returns null/false off Windows and the fallback paths are Windows literals. On Linux listing can still return stored records; get-active returns null; capture can select first stored record; logout can kill a native `steam` process and clear stored flags while registry operations silently do nothing. A swap normally fails install discovery unless a matching Windows-literal directory happens to exist; the code is not an explicit OS rejection. (`Steam:35–60,277–344`; `Registry:14–17,31–34,50–53`.)

## 3. Epic Games Launcher

### Paths, files, launch discovery

Session root is `SpecialFolder.LocalApplicationData/EpicGamesLauncher/Saved`, required to exist. INI discovery tries `Config/WindowsEditor/GameUserSettings.ini` before `Config/Windows/GameUserSettings.ini`; first existing candidate wins. Backup root: `SpecialFolder.ApplicationData/PenguinLauncher/backups/epic/<accountId>`, containing complete recursively copied `Config` and `Data` directories. No webcache/other Saved subdirectory is included. (`Epic:76–102,292–330`.)

Launcher resolution reads `HKLM\SOFTWARE\WOW6432Node\Epic Games\EpicGamesLauncher` value `AppDataPath`, probes `<value>/../Portal/Binaries/Win64/EpicGamesLauncher.exe`, returns normalized full path when found. Fallback order is `C:\Program Files (x86)\Epic Games\Launcher\Portal\Binaries\Win64\EpicGamesLauncher.exe`, then equivalent under `C:\Program Files`. Swap uses `com.epicgames.launcher://` if no executable found. Launch outcome is ignored. (`Epic:167–179,332–348`.)

### Parsing and discovery

The extractor reads whole INI and finds first regex section `[<24–36 hex characters>_General]`, case-insensitive. `hasToken` is only case-sensitive whole-file containment of both `[RememberMe]` and `Enable=True`; it neither requires a Data token nor associates Enable with that section. Missing user section produces UTC ticks as synthetic ID. Read/parse exception yields UTC ticks and false. This is not a general INI parser or vendor authentication check. (`Epic:310–324`.)

List loads stored Epic records and does no live inspection if any exist. If none, resolve Saved and INI, extract; only `hasToken=true` triggers initial record `epic_<userId>`, label `Epic Games Account`, platform ID userId, active true. Add to state and save **before** backup; then back up and append to return list. Discovery itself thus persists an account and copies session material. Get-active lists (including possible initialization) and returns first stored/listed active flag. (`Epic:34–74`.)

### Backup and copy mechanics

Backup requires Saved directory, creates account backup directory, recursively copies existing Config and Data. Copy routine creates destination, overwrites each file, recurses, and swallows exceptions at file, subdirectory, and outer levels. It returns void; backup logs success with no file-count/completeness check. Destination is never cleared, so removed source files survive as stale backup files. Symlink/reparse-point traversal is not screened in this recursion. Capture/list backup can occur while the client is running; only switch/logout stop processes. (`Epic:76–102,350–385`.)

### Switch

Stop `EpicGamesLauncher`, `EpicWebHelper` sequentially only when IsRunning; ignore each kill outcome; wait 1,500 ms. Get active via list; back up current only when its ID differs from requested. Resolve Saved **after** process termination and possible backup; null returns false with launcher already stopped. If target backup directory exists, merge-copy any Config/Data subdirectories into live Saved, without clearing live destination; missing/empty/partially readable backup can still be logged restored. Missing backup logs warning and leaves old session files intact. Set stored Epic flags by exact target ID, save (exceptions propagate), restart discovered executable or URI, ignore result, return true. Target account need not exist in state; then every Epic flag becomes false. (`Epic:104–180`.)

### Capture, add, remove, logout

- Capture needs existing Saved, not a running/authorized client. Existing INI is extracted; **hasToken is discarded**. Missing INI explicitly substitutes `(UTC ticks, true)` and still proceeds. Custom non-whitespace label wins; default `Epic Account (<first up to 8 characters of userId>)`. Emit `epic_<userId>` and active true, backup first, then clear other Epic flags, remove same ID globally, append/save. Can capture empty/disabled/expired/no-token config as an active account; fallback tick identity changes with recaptures. (`Epic:212–248`.)
- Add is state-only ID replacement. Remove only runs backup deletion when a matching Epic state record was removed; save state first, recursively delete backup, catch/log deletion failure, return true regardless of deletion outcome. It does not stop client or clear live Saved. No state match means false and orphan backup is left. (`Epic:182–210`.)
- Logout stops same processes ignoring outcomes, waits 1,000 ms, resolves chosen INI and regex-replaces `\[RememberMe\][\r\n]+Enable=.*[\r\n]+Data=.*` with literal `[RememberMe]\nEnable=False`, writes whole file even if regex made no changes. Catch/log INI errors, clear stored Epic flags/save, return true. This regex is case-sensitive and expects immediately following Enable then Data lines: reordered/indented keys, extra lines, or alternate capitalization may retain token material. It does not clear Data directory, backup files, or alternate INI candidate; no current backup/restart. (`Epic:250–290,299–308`.)

### OS limits

No Epic OS guard, Wine-prefix mapping, native alternative session layout, or Linux launcher executable resolution exists. On non-Windows registry lookup returns null; Windows literals fail in ordinary native layouts, but Saved and backups still resolve through .NET special folders and the URI fallback uses ProcessHelper's Linux `xdg-open`. WindowsEditor/Windows config naming remains hard-coded. Paths existing alone can enable state/backup actions on other OSes; this is not demonstrated Epic compatibility. (`Epic:292–348`; `Process:106–121`; `Registry:14–26`.)

## 4. Riot Games

### Paths, exact files, processes

Data base helper returns `SpecialFolder.LocalApplicationData` directly without checking empty value or directory existence. Vendor target is `<base>/Riot Games/Riot Client/Data`. Session files are exactly `RiotGamesPrivateSettings.yaml` and `RiotClientPrivateSettings.yaml`. Backup root is `SpecialFolder.ApplicationData/PenguinLauncher/backups/riot/<accountId>`, with those filenames flat in it. Despite YamlDotNet imports, this implementation does not parse YAML or identify actual Riot username/PUUID. (`Riot:4–5,89–114,206–215,259–278`.)

Stop list, in order: `RiotClientUx`, `RiotClientServices`, `VALORANT-Win64-Shipping`, `LeagueClient`, `League of Legends`. This includes game processes, not only launcher UI. Launch discovery tries `SpecialFolder.LocalApplicationData/Riot Games/Riot Client/RiotClientServices.exe`, then `C:\Riot Games\Riot Client\RiotClientServices.exe`. No registry search, configurable install root, or URI fallback. (`Riot:24–32,217–227`.)

### Discovery and active semantics

Get-active directly loads first Riot state record active true; unlike Epic/EA it does not call discovery. List returns all Riot state records. Only if zero exist does it check existence of `RiotGamesPrivateSettings.yaml`, not its content/auth validity. If present, create fixed ID `riot_active_profile`, display `Riot Active Profile`, platform ID `Active User`, active true; save state before backup, append record. Any existing Riot record suppresses live discovery. (`Riot:43–83`.)

### Backup

Resolve base; only null returns early (no directory existence check). Create backup directory outside try. Within one try copy existing private settings first, existing client settings second, overwriting; catch/log any exception and do not rethrow. Failure on first copy skips the second. Neither missing file makes backup fail, and old backup files are not cleared. Backup's task result cannot indicate completeness. (`Riot:89–114`.)

### Switch

Stop listed running processes sequentially, ignore outcomes, wait 1,500 ms. Get stored active; if any, back it up **even when its ID equals target**, potentially overwriting the target snapshot with the current live session. Resolve base; null logs/returns false, although helper generally returns a string rather than a meaningful installation check. Create target Data directory. If target `RiotGamesPrivateSettings.yaml` backup exists, overwrite live file; otherwise warn and delete existing live private-settings file to force relogin. If target client-settings backup exists, overwrite; if absent, **leave previous live RiotClientPrivateSettings.yaml**. Copy/deletion exceptions propagate; no rollback, so first-file restore/delete may precede second-file failure. Set stored Riot flags by exact target ID and save, attempt found executable only, ignore launch result, return true. No backup still yields true after deliberate private-settings deletion, and missing launcher yields true without launching. (`Riot:123–204`.)

### Capture, add, remove, logout

- Capture requires existence of live RiotGamesPrivateSettings.yaml, not valid YAML or a running client. ID is `riot_<UTC ticks>`; PlatformUserId is that entire synthetic account ID; default label is `Riot Profile {DateTime.Now:MMM dd HH:mm}` in local time, unless custom non-whitespace label supplied. Backup first; then load state, clear Riot active flags, append new active record, save. No dedup: each capture generates another profile. Backup copy failures may be swallowed before recording success. (`Riot:259–294`.)
- Add replaces any global same ID in state only. Remove matches Riot+ID, saves state, recursively deletes backup inside caught block, returns true even if deletion fails; no record means false/orphan retained. Does not touch live vendor files. (`Riot:229–257`.)
- Logout stops same launcher/game process list, waits 1,000 ms, deletes only `RiotGamesPrivateSettings.yaml` inside caught block, leaves `RiotClientPrivateSettings.yaml`, marks all stored Riot accounts inactive/save, returns true. No pre-logout backup or relaunch. Delete failure is logged but does not make false. (`Riot:296–334`.)

### OS limits

No OS gate/Wine path/native alternative. SpecialFolder base can be non-Windows or empty; helper's null check is not a verified installation predicate. Switch can create a Riot Windows-style subdirectory tree under the returned base before marking records active. Launcher probes `.exe` and Windows literal; it does not launch native Linux Riot software. (`Riot:147–156,206–227`.)

## 5. EA App / Origin

### Paths, files, processes, launcher lookup

Session root discovery prefers existing `SpecialFolder.LocalApplicationData/Electronic Arts/EA Desktop`; only if absent does it try existing `<LocalApplicationData>/Origin`. Presence of EA root suppresses Origin inspection even if EA folder has no user INIs. Backup root: `SpecialFolder.ApplicationData/PenguinLauncher/backups/ea/<accountId>`. Flat backup copies every top-level `user_*.ini`, optional `cookie.ini`, optional `telemetry.ini`; it does not isolate files belonging to selected ID. (`EA:78–103,295–305,333–337`.)

Stop list, in order: `EADesktop`, `EABackgroundService`, `EALauncher`, `Origin`, `OriginWebHelperService`. This attempts service process termination too; helper failures/timeouts do not abort. Launcher discovery null-coalesces `HKLM\SOFTWARE\Electronic Arts\EA Desktop` `InstallLocation` with `HKLM\SOFTWARE\WOW6432Node\Origin` `ClientPath`. If registry value is an existing file, use it directly. Otherwise call `Path.GetDirectoryName(reg)` and probe EADesktop.exe then EALauncher.exe **under that parent**, not necessarily inside the registry directory itself. A directory-style InstallLocation can therefore miss its own contents. A non-null unusable EA value suppresses Origin registry lookup. Fallbacks: `C:\Program Files\Electronic Arts\EA Desktop\EA Desktop\EADesktop.exe`, then EALauncher.exe in same directory, then `C:\Program Files (x86)\Origin\Origin.exe`. No executable leads to `origin://`. (`EA:22–29,168–180,339–365`.)

### INI parsing and discovery

Parser computes fallback ID from unanchored, case-sensitive filename regex `user_(\d+)`, otherwise UTC ticks. Read lines; every line starting exactly at column zero with `user.userid=` (case-insensitive) replaces the candidate content ID with trimmed suffix; last matching line wins, including empty string. No section context, leading-space tolerance, quoting/unescaping, numeric/path validation, persona extraction, or token validation. Successful return is `(contentUserId ?? filenameId, null)`; catch returns `(UTC ticks, null)` rather than preserving filename ID. Persona is always null in this implementation. (`EA:307–331`.)

List loads EA state records; only if zero does it resolve root and enumerate top-level `user_*.ini`. Uses filesystem array's first entry, unsorted and not selected by authentication/most-recent marker. Parse it and create `ea_<userId>`, label persona or `EA App User` (here always default), platform ID userId, active true. Save state before backup, then append result. Get-active calls list and returns first active record, so it can bootstrap state/backups. Existing EA records stop any live-session discovery. (`EA:37–76`.)

### Backup and switch

Backup checks root existence, creates backup directory, enumerates/copies all user INIs with individual copy catches, then optional cookie/telemetry copies with catches; logs backup regardless of copy success. Directory creation/enumeration outside catches can throw. Backup destination is never cleared; stale files remain. (`EA:78–103`.)

Switch stops listed running processes sequentially, ignores outcomes, waits 1,500 ms. Get-active (can auto-discover), back up active only if different ID. Resolve root after stopping; null returns false. If target backup directory exists: enumerate/delete all live user_*.ini (each delete caught), enumerate **every top-level file in backup directory**, copy each into live root with overwrite and individual exceptions swallowed. Not restricted to known backup names and no recursive restore. Missing target directory only warns; old session remains. Does not clear live cookie.ini/telemetry.ini before restore, so absent backup copies leave those old files. Even an empty backup can delete all user INIs then be logged restored. Set stored EA active flags by exact target ID and save, launch executable or origin URI ignoring result, return true. Directory enumeration/state save/launcher-path calculation exceptions may propagate after destructive work; per-file restore failures do not make false. (`EA:105–181`.)

### Capture, add, remove, logout

- Capture requires only discovered root. Enumerate user INIs; if none, use UTC ticks and still create active account. If any, parse unsorted first. Label custom non-whitespace string or persona or `EA Account (<first up to 8 characters of ID>)`; persona always null. Backup first, clear EA flags, remove same ID globally, add/save. No user file or valid authentication token is required. Empty parsed user ID produces local ID `ea_` and an empty default parenthesized prefix; raw content ID is not normalized. (`EA:213–257,307–331`.)
- Add replaces global same ID, stores only. Remove matches platform+ID, saves state before recursive backup deletion; catches deletion errors, still true; no live file/registry/process changes. No state match leaves orphan backup. (`EA:183–211`.)
- Logout stops process/service list, waits 1,000 ms, deletes all top-level user_*.ini and cookie.ini with individual exceptions swallowed. Retains telemetry.ini, other session files, all backups, and data under nonselected Origin/EA root. Mark all EA state flags inactive/save, return true. No backup of just-stopped session and no relaunch. Enumeration can propagate even though individual deletes are caught. (`EA:259–305`.)

### OS limits

No explicit OS gate, Wine-prefix lookup, or native Linux session/executable layout. Root uses .NET special folders but Windows vendor subdirectory names; executable probes/registry assumptions remain Windows-oriented. Linux URI launch goes through xdg-open. Existing matching directories could enable capture/logout/backup on non-Windows systems without validating a usable vendor installation. (`EA:295–365`; `Process:106–113`; `Registry:14–26`.)

## 6. Process helper — exact behaviors and trust boundary

### Kill and running checks

`KillProcess(name, timeoutMs=10000)` gets all processes with the supplied name. If none, return true. Iterate returned processes, if not exited call `Kill(entireProcessTree:true)`, catch all exceptions silently. After kill loop, start stopwatch and poll fresh process-name enumeration every 250 ms until timeout; return true once none exist, otherwise final enumeration result. Name enumeration itself is not caught. Timeout applies to polling after kill attempts, not a guaranteed whole-call deadline. Newly started same-name processes are seen by polling but are not re-killed. No cancellation, graceful shutdown, ownership/path filter, or disposal of Process objects. `IsRunning` is raw process-name count >0, without try/catch. (`Process:14–52`.)

Consequences: attempts apply to every matching process and its descendants, not only a known launcher installation. All platform swappers continue after a false kill outcome; only Steam warns. A surviving/service-respawned client can race file copy, rewrite config, or keep locks. No vendor stop/readback assurance is provided. (`Process:14–44`; switch/logout sections.)

### Launch and URI execution

- `Launch(path, arguments="", useShellExecute=true)` constructs ProcessStartInfo FileName/Arguments/UseShellExecute, returns Process.Start result, catches all failures to null. It does not wait despite the comment's suggestion of optional waiting, set working directory, check process readiness, or verify requested identity. (`Process:54–73`.)
- `LaunchUri(uri)` recognizes case-insensitive `exec://`; strips prefix and treats the remainder as a command. Windows starts `cmd.exe` with Arguments `/c <cmd>`, CreateNoWindow true, UseShellExecute false. Every non-Windows OS starts `/bin/sh` with Arguments `-c "<cmd with double quotes backslash-escaped>"`, UseShellExecute false. Shell operators/expansion are deliberately not neutralized: this is arbitrary command execution when an untrusted caller can supply URI content. Double-quote replacement is not a general shell-safe serializer. (`Process:78–104`.)
- Other URIs on Linux invoke `xdg-open` with quoted URI in Arguments and no shell execute. On other OSes URI is FileName with shell execute true. No scheme allowlist/URI escaping/trust check; whole method catches exceptions to null. Argument-string quoting cannot be presumed correct for every embedded quote. External caller validation is out of scope; this is a helper-level trust-boundary risk, not a demonstrated remote exploit. (`Process:106–127`.)

## 7. Registry helper — exact behaviors and edge cases

Every public method gates Windows: non-Windows GetValue -> null, SetValue/SetDword -> false, GetSubKeyNames/GetValueNames -> empty arrays. On Windows all public methods catch any failure and return those same sentinels, making missing key, denied permission, invalid path, and other errors indistinguishable. (`Registry:14–98`.)

OpenKey splits path on first backslash only, requires two parts, uppercases hive prefix, recognizes full/abbreviated HKLM/HKCU/HKCR/HKU, then calls root.OpenSubKey(subpath,writable). Unsupported hive/forward-slash-only/root-only path returns null; prefix whitespace is not trimmed. It does not create keys, choose explicit RegistryView/32-/64-bit view, or expose errors. GetValue calls ToString on any registry value (not a type-safe string read). SetValue uses RegistryValueKind.String; SetDword uses DWord. Existing key required for successful write. (`Registry:19–20,36–39,55–58,100–117`.)

Steam ignores write booleans and can log that AutoLoginUser was set when it was not. Install lookups in Steam/EA use null coalescing, so only null causes trying the next registry key; nonempty but unusable or even empty first values are not retried at the second key. (`Steam:175–180,332–335`; `EA:341–355`.)

## 8. Minimal VDF parser — parsing and rewrite hazards

### Tree and parsing

VdfNode contains optional Value and case-insensitive Dictionary children; indexer returns null for missing child; HasChildren means count >0. Regex tokenization recognizes quoted strings whose contents contain no double quote, plus literal opening and closing braces. All other text is ignored, including unquoted fields, formatting, and much comment syntax. It does not handle escaped quotes, decode escaped backslashes, formally discard comments, or validate source syntax. Quoted strings/braces inside comments can still become tokens. (`VDF:13–39`.)

Parse starts root on stack. Standalone opening brace is skipped. Closing brace pops only when nested, so extra closing braces are tolerated. Each other token becomes key; end-of-token-stream drops a dangling key. If next token is `{`, create/replace child and push; if next token is not `}`, store a scalar pair; if next is `}`, leave it for next iteration to close. Duplicate keys, including case-only variants, overwrite previous values/sections. Unclosed sections return a partial tree instead of throwing; no depth/size limits or diagnostics. An unmatched quote can change what regex sees rather than producing a parse error. (`VDF:31–85`.)

ParseFile reads UTF-8 synchronously, exceptions propagate to callers. Serialize enumerates dictionary children; nodes with children emit quoted section key/braces/recursive indentation, otherwise quoted scalar with null -> empty string. It does not escape embedded quotes/control characters/backslashes, preserve comments/original whitespace/duplicate keys, or distinguish empty object from empty scalar. Empty sections serialize as `"key" ""`; a node with both Value and children discards Value on serialization. Root.Value is not emitted. Environment line endings are used by StringBuilder.AppendLine. (`VDF:90–121,123–128`.)

### Implications for Steam edits

Steam swap/remove rewrite the whole VDF through this parser even for a small flag/entry change. Comment removal, duplicate collapse, malformed-input acceptance, escaped-quote misparsing, and empty-section changes can alter unrelated configuration. A parse returning `users=null` is treated as absence, not corruption; malformed partial trees can be written back. Direct writes lack backup, syntax-preservation, atomic replace, or parse-after-write recovery. These are code-level risks, not evidence that a particular installed Steam file is currently damaged. (`Steam:146–187,249–265`; `VDF:24–121`.)

## 9. Cross-platform mutation/recovery risk ledger

| Finding | Implementation evidence | Operational implication (static inference) |
|---|---|---|
| Success means attempted local workflow, not accepted vendor login | Steam:190–218; Epic:134–179; Riot:158–203; EA:135–180 | False positives for missing backup, absent executable, ignored launch, partial copies, registry failure. Stored active flags can disagree with actual vendor identity. |
| Authentication-sensitive snapshots use plain filesystem copies | Epic:76–102; Riot:89–114; EA:78–103 | No encryption/redaction/ACL hardening is implemented in these files; protection relies on external filesystem/user context. Do not print captured tokens during testing. |
| Raw account IDs form backup paths | Epic:326–330; Riot:211–215; EA:333–337 | No invalid-character, separator, rooted-path, traversal, canonical-containment, or symlink checks. Supplied IDs can influence copy sources/destinations and recursive deletion outside intended account subtree if accepted upstream. Reachability depends on outside callers. EA also derives IDs from unrestricted INI content. |
| Destructive operation can precede readiness check | Epic:108–132; Riot:127–172; EA:109–141; Steam:129–186 | Clients can be stopped before missing paths are discovered; Riot may delete live private settings and EA may delete user INIs before usable restoration. No automatic previous-session rollback. |
| Partial backup accepted | Epic:350–385; Riot:98–113; EA:83–101 | Empty/incomplete backups can be persisted as usable records and later replace/delete good live files. No manifest/checksum/version or completeness marker. |
| Stale backups/destination merges | Epic:84–98,137–147; Riot:102–106,175–182; EA:86–99,138–148 | Backup refresh does not remove obsolete files. Epic merge leaves old live files, Riot leaves old client settings when absent, EA leaves cookie/telemetry when absent; identities can be mixed. |
| Same-target Riot refresh overwrites snapshot | Riot:139–144 | Stored active intent can cause live files from an unexpected session to replace the desired target backup before restore. Epic/EA skip same-ID refresh. |
| Discovery writes state before backing up | Epic:64–67; Riot:74–77; EA:67–70 | A thrown backup failure can leave state initialized while the list call fails; later lists skip initialization because a record exists. Aggregate coordinator continues after exceptions. |
| Remove is not vendor logout or secure deletion | Epic:193–209; Riot:240–256; EA:194–210; Steam:239–274 | Removing active record does not switch/close session. Backup deletion failure still reports success; orphan backups not represented in state are left. Steam uniquely edits vendor VDF while client may run. |
| Logout can discard newest unbacked session changes | Steam:307–328; Epic:250–290; Riot:296–334; EA:259–293 | No logout implementation backs up first. Epic regex can leave tokens, Riot leaves second YAML, EA leaves telemetry/alternate root, Steam leaves VDF flags. None verifies vendor-side logout. |
| No operation-level concurrency control in inspected files | Coordinator:27–86; all per-platform load/edit/save flows | Concurrent captures/swaps/removes can interleave snapshots, flags, vendor copies, and state saves; storage-level safeguards are out of scope. |
| Synthetic identities and list heuristics | Steam:285–293; Epic:315–322; Riot:67–73,267–278; EA:53–57,218–239,312–325 | Capture labels/IDs need not correspond to actual authenticated account; recapture may duplicate same profile or choose first unrelated user. |
| Helpers lose error specificity | Process:28–31,69–72,123–126; Registry:22–25,41–44; VDF:31–85 | Missing, denied, timed-out, malformed, and unsupported cases are collapsed or tolerated. Troubleshooting cannot rely on booleans/logged success alone. |
| Windows-specific swapping despite portable process helper | Steam:330–344; Epic:299–348; Riot:206–227; EA:295–365 | Linux xdg-open/exec support exists at helper level, not validated Linux account-swapping support. No swapper implements Wine prefixes or native vendor layouts. |

## 10. Safe follow-up verification targets (not performed)

If further work is commissioned, use isolated fake filesystem/state/process abstractions rather than real vendor mutations: assert no-target Steam behavior; AccountName versus persona active lookup; malformed/escaped/commented VDF round trips; empty-section serialization; Epic missing-token capture and alternative RememberMe key layouts; Riot missing second YAML and same-target refresh; EA empty backup/no-INI capture/content-ID validation and directory-style registry install path; injected copy/kill/launch failures; canonical backup-path containment; concurrent operations; remove failure/orphan handling. Live vendor behavior would require separately authorized OS/client-specific validation. The current deliverable establishes code behavior and risks only.
