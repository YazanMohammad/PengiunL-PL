# Penguin Launcher — hosting, API, models, build, and backend tests

## Scope and evidence standard

- Repository: `C:/Users/Yzn/Desktop/project/PengiunL-PL`.
- Assignment: all **30** entries whose manifest group is `hosting-api-tests`; every assigned file was read completely, with no truncated reads. Assigned source/config totals **2,929 lines**. SHA-256 values for all 30 files were recomputed and match `inventory.json`.
- Manifest snapshot: `2026-10-14T09:03:54.333186+03:00`, recorded HEAD `c0c2de3e173683822e872d1e18315db8d00d437f`. The recorded HEAD is manifest metadata, not a fresh Git assertion.
- This is static inspection, **not** a build, test run, application launch, native-window smoke test, package audit, or network probe. No project, dependency, vendor-launcher, user-state, or credential files were modified/read for runtime data. Only scratch inspection artifacts were written.
- References below are repository-relative `path:line` anchors. Coverage JSON contains only assigned files. Two additional source files were fully cross-read solely to clarify persistence and account orchestration: `src/PenguinLauncher/Services/Storage/JsonStorageService.cs` and `src/PenguinLauncher/Services/AccountSwapper/AccountSwapperService.cs`; neither is claimed in assigned coverage.
- No runtime session token or bootstrap credential was collected or included. Test fixtures use synthetic credentials, whose values are deliberately omitted here.

## 1. Startup, ownership, and dependency injection

### Modes and web-root discovery

`Program.Main` is `[STAThread]` and catches exceptions around essentially the whole lifecycle (`src/PenguinLauncher/Program.cs:20`, `:208`). Flags are exact/case-sensitive array membership tests: `--scan-only` wins even when `--server-only` is also present; otherwise server-only wins over default Desktop (`src/PenguinLauncher/Hosting/LaunchMode.cs:7`). Other arguments remain available to ASP.NET builder configuration.

Web root selects the first candidate containing both a directory and `index.html`, in this order: executable-base `wwwroot`; current-directory `wwwroot`; current-directory `src/PenguinLauncher/wwwroot`; base/../../../wwwroot; base/../../../../src/PenguinLauncher/wwwroot. If none qualifies it chooses base `wwwroot` anyway. ContentRoot is executable base, not current directory (`src/PenguinLauncher/Program.cs:29-46`). Relative candidates are not explicitly normalized at selection. Static middleware is added if the chosen directory exists, even if no index exists (`:122`).

### Singleton composition

All explicitly registered application services are singletons (`src/PenguinLauncher/Program.cs:55-77`):

| Service | Registrations / composition |
|---|---|
| `JsonStorageService` | Concrete singleton storage |
| `IAccountSwapper` | Steam, Riot, Epic, EA, in that order |
| `AccountSwapperService` | Aggregator over registered swappers |
| `SteamMetadataService` | Concrete Steam title/cache service |
| `IGameScanner` | Steam, Riot, Epic, EA, LinuxDesktop, in that order |
| `GameScannerService` | Scanner aggregator |
| `LaunchManagerService` | Launch orchestration |

No LinuxNative account swapper is registered, despite LinuxNative being a platform/scanner. Logger/hosting dependencies come from builder services. The inspected Program does not register ASP.NET Authentication/Authorization schemes or generic CORS middleware; a custom boundary checks every API path. No forwarded-header middleware is installed in this Program.

### Mode-specific lifecycle

1. Builder configuration, DI, and loopback Kestrel post-configuration happen before `builder.Build()` (`Program.cs:79-81`).
2. **ScanOnly** branches immediately after Build, resolves the real GameScannerService, synchronously calls `ScanAllAsync`, prints total count and details for non-Steam games, then returns without starting HTTP, constructing a policy, validating session environment variables, or opening Photino (`Program.cs:83-97`). It is HTTP-offline, not a side-effect-free dry run: it uses real scanners/storage. No app disposal is explicit on this return.
3. Other modes create the immutable policy using builder Development environment plus `PENGUIN_SESSION_TOKEN` and `PENGUIN_DEV_ORIGIN`, before HTTP startup (`Program.cs:99-103`).
4. **ServerOnly** calls `LocalApiHost.RunServerAsync`, which awaits StartAsync, calls the readiness callback once, waits for shutdown/cancellation, then always calls DisposeAsync in a finally block, including startup failure (`LocalApiHost.cs:32-44`). Program announces the fixed localhost URL, not the token (`Program.cs:178-183`).
5. **Desktop** synchronously blocks on StartAsync on the caller thread; only after successful startup does it create/deliver the bootstrap URI and invoke the window callback (`LocalApiHost.cs:23-30`). This preserves Photino construction on Main's STA thread despite asynchronous startup. Window title Penguin Launcher, explicit 1400×900 dimensions, centered/resizable, DevTools only in Development, native logging verbosity 0; Load receives bootstrap AbsoluteUri and WaitForClose blocks (`Program.cs:193-206`). No explicit StopAsync/DisposeAsync occurs after window close, callback exception, or desktop startup failure.
6. Outer catch formats a fixed generic startup error, writes it to stderr and overwrites `crash.log` under executable base (`Program.cs:208-213`; `LocalApiHost.cs:47`). Exception details/inner errors are not logged here. The crash-log write is itself unguarded; a permissions/I/O error while writing it can escape. No nonzero exit status is explicitly set; caught startup failure simply reaches the end of void Main.

### Loopback listener boundary

`ConfigureLoopback` uses `Services.PostConfigure<KestrelServerOptions>` to replace the active configuration loader with an empty configuration, `reloadOnChange:false`, and call `ListenLocalhost(5100)` (`LocalApiHost.cs:12-20`). This deliberately overrides normal URL/configured-endpoint paths and isolates the active loader from host configuration reloads. Tests preserve Kestrel binding logic but substitute a recording transport, expecting exactly IPv4 and IPv6 loopback at 5100 (`tests/PenguinLauncher.Tests/Hosting/LocalApiHostTests.cs:275-341`). This is not proof of actual socket binding availability, port conflict behavior, TLS, or native packaging on this machine. Program exposes HTTP only; no HTTPS/redirection setup is present.

## 2. Session credential, Host, Origin, fetch metadata, and CORS

### Immutable policy

`ApiSessionPolicy` stores private credential bytes and optional parsed development authority (`src/PenguinLauncher/Hosting/ApiSessionPolicy.cs:9-18`). Desktop always generates 32 cryptographically random bytes and ignores configuredToken. ServerOnly requires exactly 43 unpadded canonical base64url characters encoding 32 bytes. Decode + re-encode equality rejects noncanonical pad bits, padding, whitespace, and non-url alphabet (`:21-45`, `:78-95`). Invalid configuration throws only `ArgumentException("Invalid API session configuration.")`, no parameter name or inner error (`:129`).

Authorization must be exactly one header value, total length 50, prefix `Bearer ` with scheme case ignored and exactly one literal space, followed by the canonical token. Credential bytes use `CryptographicOperations.FixedTimeEquals` (`:50-62`). There is no cookie fallback, query-token acceptance, anonymous health exception, per-user role, expiry, logout/revocation route, or rotation within this policy. Desktop policy lifetime acts as process/session rotation; server-only reuse is operator-configured. Bootstrap delivery is only `http://localhost:5100/#penguin-session=<credential>` (`:76`); fragment rather than query/path is the intended secret-delivery location. Neither policy ToString nor startup-failure formatting prints its credential.

Host authority grammar is intentionally narrower than general URI parsing: host must be case-insensitive `localhost`, exact `127.0.0.1`, or exact `[::1]`; explicit decimal port must be 1..65535 and canonical text (no leading zero/sign/space), and allowed request port is exactly 5100 (`:64-65`, `:104-126`). Trailing dot, aliases, expanded IPv6, shorthand IPv4, userinfo, commas, paths, or hostnames containing localhost are rejected. Authority parsing does not consult DNS or forwarded headers.

Origin must begin with case-sensitive `http://` and contain only that authority grammar, with no path, slash, query, fragment, or userinfo (`:97-102`). A present Origin must match the actual accepted Host authority exactly after host canonicalization, **or** the configured development authority (`:67-74`). `localhost` and `127.0.0.1` are not interchangeable same-origin aliases. No Origin header is valid for command-line callers; an explicitly empty/null Origin value is invalid.

Development origin configuration exists only when **both ServerOnly and Development** are true. It accepts a canonical loopback HTTP origin at any valid port except 5100, and is normalized to lower-case host plus explicit port. Empty environment value is invalid, not equivalent to unset. Merely being in Development grants nothing if PENGUIN_DEV_ORIGIN is absent (`:21-32`).

### Middleware ordering and exact guard outcomes

Program installs `UseLocalApiBoundary` **before** its exception handler, static/default-file middleware, and endpoint/fallback mappings (`Program.cs:103-156`). Boundary decision order (`src/PenguinLauncher/Hosting/LocalApiBoundary.cs:7-97`):

1. If parsed `Request.Path` is `/api` or starts with the `/api` path segment, ignoring case, register an OnStarting callback setting `Cache-Control:no-store` (`:10-18`, `:102-103`). `/apiary` is not API. This callback overrides downstream cache policy and survives tested exception-response clearing.
2. For **every request, including static files and SPA**, require exactly one Host header accepted by policy; otherwise JSON **403** `{error:"Request not allowed."}` (`:20-25`). Non-API host rejection does not get API's no-store registration.
3. Non-API requests then pass through without Origin, fetch-metadata, token, or CORS checks (`:27-31`). Static assets/SPA remain anonymous, subject to Host validation.
4. For API, if Origin header exists, require exactly one valid allowed Origin; otherwise same JSON **403** (`:33-39`). Valid token does not compensate for disallowed Host/Origin.
5. If the actual present Origin is the configured development origin, schedule OnStarting `Access-Control-Allow-Origin:<normalized configured origin>` and append `Vary:Origin`, preserving downstream Vary values (`:41-53`). This makes later API 200/400/401/403/404/500 responses readable to that origin. No Allow-Credentials, wildcard, cookie auth, or Expose-Headers is added.
6. Split every Sec-Fetch-Site header value by commas and trim parts; any case-insensitive `cross-site` causes JSON **403**, unless it is that explicit development origin (`:55-61`). Unknown or absent values are not otherwise rejected. The implementation checks fetch metadata only for API paths.
7. **OPTIONS plus presence of either preflight declaration header** is recognized as preflight. It is allowed only for development Origin, exactly one requested method with exact uppercase GET/POST/DELETE/HEAD, at most one requested-headers field, and requested header tokens limited case-insensitively to Authorization or Content-Type (`:63-87`). Missing or empty single requested-headers field is allowed; malformed comma empty elements are rejected. Success is **204**, empty body, no token required, Allow-Methods echoes the requested method, Allow-Headers echoes trimmed requested tokens when nonempty, and no downstream handler runs. Invalid preflight returns **403**; the allowed development origin can still receive the previously registered readable CORS error. Preflight does not check whether a route actually exists or supports the requested method.
8. All remaining API requests require authorized Bearer; otherwise JSON **401** `{error:"Authentication required."}` plus `WWW-Authenticate:Bearer` (`:90-95`). Plain OPTIONS without preflight declarations is not exempt. HEAD/unknown methods and unknown API paths still require authentication before routing/binding.
9. Authorized API proceeds to downstream binding/handler/routing.

Boundary error helpers explicitly use JSON, not RFC ProblemDetails. Unknown API fallback is JSON **404** `{error:"API endpoint not found."}` (`:105-111`). All API boundary responses get no-store. Forwarded, X-Forwarded-Host/Proto/Origin, request scheme, remote IP, and Referer are not authorization inputs in this implementation. The socket loopback constraint and explicit Host policy are separate protections.

### Raw request target and framework normalization limitation

No assigned production/test source accesses `IHttpRequestFeature.RawTarget`, validates a raw request-line target, or establishes raw socket HTTP tests. API classification uses parsed `Request.Path.StartsWithSegments`; route dispatch also relies on ASP.NET parsing/routing. `ApiBoundaryFixture.SendRawAsync` is **direct TestServer context construction**, not a raw wire request (`tests/PenguinLauncher.Tests/Fixtures/ApiBoundaryFixture.cs:110-130`): it preserves explicitly set malformed headers/Path that HttpClient would normalize, but does not exercise Kestrel request-line normalization. Normal HttpClient tests likewise normalize URI input. Consequently encoded separators, encoded/dot segments, backslashes, absolute-form targets, duplicate-Host wire parsing, and Host/request-target disagreement are not established here. This is a coverage ambiguity, **not evidence of an exploitable bypass**. No stronger rawtarget guarantee should be inferred from the fixture method name.

## 3. Exact API route table and handler contracts

**15 explicitly mapped application routes.** Paths below preserve literal MapGroup + MapGet/MapPost patterns; trailing slash and case variants can be matched by framework routing, but the guard fixture has a separate stricter allowlist that is not production behavior. All production API routes inherit the global guards above, including health/system diagnostics. Every Account/Game/Launch handler catches `Exception` and returns **500 ProblemDetails** with `detail=ex.Message`; model-binding/framework failures can occur before the handler and need not share these shapes. Program's downstream global exception handler returns **500** `{error:ex.Message}` or its generic fallback (`Program.cs:108-119`). Numeric bool parse errors, malformed JSON, missing/empty request bodies, wrong media types, and method mismatches have framework behavior not exhaustively tested by this group.

| Verb | Literal route | Body / query | Success output and action | Handler guards / non-success | Evidence |
|---|---|---|---|---|---|
| GET | `/api/games/` | Optional query `bool? rescan`; null becomes false | 200 JSON `List<Game>` from GetGamesAsync(forceRescan) | 500 caught exception; invalid query bool binding is outside handler | `src/PenguinLauncher/Endpoints/GameEndpoints.cs:11-22` |
| POST | `/api/games/scan` | No bound body | 200 JSON `List<Game>` from ScanAllAsync | 500 caught exception | `GameEndpoints.cs:24-34` |
| GET | `/api/accounts/` | None | 200 JSON `List<Account>` from all swappers | 500 caught exception; cross-read aggregator catches individual enumeration errors, logs them, and can return a partial list | `src/PenguinLauncher/Endpoints/AccountEndpoints.cs:13-24` |
| GET | `/api/accounts/{platform}` | String route platform | 200 JSON accounts from that swapper | 400 `{error:"Unknown platform: <platform>"}` if Enum.TryParse fails; 404 `{error:"No swapper available for platform: <platform>"}` if parsed platform lacks swapper; 500 | `AccountEndpoints.cs:26-43` |
| POST | `/api/accounts/map` | Nullable GameAccountMapping `{gameId,accountId}` | Load state, assign dictionary entry, save; 200 `{success:true,gameId,accountId}` | Null body or either null/empty/whitespace ID: 400 `{error:"GameId and AccountId are required."}`; 500. No game/account existence validation or ID trimming | `AccountEndpoints.cs:45-61`, `:224` |
| POST | `/api/accounts/swap` | Nullable SwapAccountRequest `{accountId}` | Search saved accounts first, then discovered accounts; SwapAccountAsync; 200 `{success:true,account:<Account>}` | Null/blank accountId: 400 `{error:"AccountId is required."}`; not found: 404 `{error:"Account '<id>' not found."}`; false swap: 422 `{error:"Failed to hot-swap to <DisplayName> (<Platform>). Please ensure launcher is closed."}`; 500 | `AccountEndpoints.cs:63-88`, `:225` |
| POST | `/api/accounts/add` | Nullable AddAccountRequest `{displayName,platform,platformUserId?}` | Parse platform; choose supplied nonblank platformUserId unchanged, else UTC ticks string; ID `<request.Platform.ToLowerInvariant()>_<userId>`; displayName trimmed, IsActive false; AddAccountAsync; 200 Account | Null body: 400 `Request body is required.`; parse failure: 400 `Invalid platform: <platform>`; blank displayName: 400 `Display name is required.`; false add: 422 `Failed to add profile.`; 500 | `AccountEndpoints.cs:90-124`, `:226` |
| DELETE | `/api/accounts/{id}` | String route id | RemoveAccountAsync; 200 `{success:true,message:"Account removed"}` | Blank id: 400 `Account id is required.`; false remove: 404 `Account not found`; 500 | `AccountEndpoints.cs:126-142` |
| POST | `/api/accounts/capture` | Nullable CaptureSessionRequest `{platform,displayName?}` | CaptureActiveSessionAsync parsed platform and untrimmed optional displayName; 200 captured Account | Null/blank platform: 400 `Platform is required.`; parse failure: 400 `Invalid platform: <platform>`; null capture: 422 `No active session detected for platform: <platform>. Please log in first.`; 500 | `AccountEndpoints.cs:144-163`, `:227` |
| POST | `/api/accounts/logout/{platform}` | String route platform; no bound body | LogoutPlatformAsync; 200 `{success:true,message:"Logged out of <platform>"}` | Parse failure: 400 `Invalid platform: <platform>`; false logout: 422 `Failed to logout of <platform>`; 500 | `AccountEndpoints.cs:165-181` |
| POST | `/api/accounts/rename` | Nullable RenameAccountRequest `{accountId,newDisplayName}` | Search saved accounts, then discovery; discovered-only match is added to saved Accounts with trimmed new name; saved match replaced by record copy; save; 200 renamed Account | Null/blank accountId: 400 `AccountId is required.`; blank newDisplayName: 400 `New display name cannot be empty.`; missing account: 404 `Account not found.`; 500 | `AccountEndpoints.cs:183-220`, `:228` |
| GET | `/api/launch/preflight/{gameId}` | String route gameId | CheckForConflictAsync; 200 `{hasConflict:true,conflict:<ConflictInfo>}` or `{hasConflict:false}` | Blank gameId: 400 `GameId is required.`; 500. Handler has no explicit game-not-found response; any null service conflict maps to false | `src/PenguinLauncher/Endpoints/LaunchEndpoints.cs:16-32` |
| POST | `/api/launch/` | Nullable LaunchRequest `{gameId,accountId?}` | LaunchGameAsync; 200 LaunchResult when Success | Null/blank gameId: 400 `GameId is required.`; false result: **422 LaunchResult**, not `{error}`; 500 | `LaunchEndpoints.cs:38-54` |
| GET | `/api/system/info` | None | 200 `{os,isWindows,isLinux,machineName,framework,architecture}`; OS uses Windows else Linux else macOS, framework Environment.Version, architecture ProcessArchitecture | No handler-level guard/catch; global boundary and exception pipeline apply | `src/PenguinLauncher/Program.cs:137-145` |
| GET | `/api/health` | None | 200 `{status:"healthy",version:"1.0.0",timestamp:<UTC DateTime>}` | No handler-level guard/catch; token is still mandatory | `Program.cs:148-153` |

For abbreviated error text in table cells, the exact shape is `{error:"<text>"}` except specifically identified ProblemDetails and LaunchResult. Error punctuation above follows source; remove-account `Account not found` has no period, rename `Account not found.` does.

### Fallback and static behavior

- Explicit `/api/{**path}` fallback handles dotted unknown paths too, alongside generic nonfile SPA fallback. Generic fallback independently checks IsApiPath so bare `/api` cannot return HTML (`Program.cs:155-175`). Authenticated unknown API is JSON 404, anonymous unknown API is 401 first.
- For non-API navigation, serve selected index file as `text/html; charset=utf-8`; if absent return 404 text `Penguin Launcher: index.html not found.`. Missing ordinary file-like assets remain framework 404, not HTML; this is characterized by the synthetic fallback fixture (`tests/PenguinLauncher.Tests/Hosting/LocalApiBoundaryTests.cs:279-299`).
- Static/default-file middleware precedes API mappings. There is no separate ban on serving physical files under an `/api/...` path if such files are later placed in wwwroot; boundary still classifies/authenticates them and applies no-store. Current file content under wwwroot belongs to the frontend inspection, not this assignment.
- Health version is a hard-coded display string, not a csproj Version or assembly-derived value. Health returning healthy is not a dependency readiness/persistence/native-compatibility check.

## 4. Models, defaults, and serialization

`Program.cs:49-53` adds parameterless `JsonStringEnumConverter` to HTTP JSON options. ASP.NET HTTP JSON web defaults imply camelCase properties; direct JsonContractTests separately construct `JsonSerializerOptions(JsonSerializerDefaults.Web)` and add the same converter (`tests/PenguinLauncher.Tests/Models/JsonContractTests.cs:8-16`). Those tests intentionally do not verify Program wiring. No explicit ignore-null, required-constructor-parameter, custom naming, per-field secret-redaction, or enum-defined-only validation is configured in this assignment. Non-null C# annotations are not endpoint validation; request guards explicitly handle nulls/missing properties.

| Model | Fields / defaults | Evidence |
|---|---|---|
| `Account` record | Required constructor fields `Id, DisplayName, Platform, PlatformUserId, IsActive`; nullable init properties `SessionBackupPath` and `DateTime? LastLogin` default null. No JsonIgnore attributes; returned Account includes session-backup path metadata and login timestamp when populated | `src/PenguinLauncher/Models/Account.cs:3-19` |
| `AppState` mutable class | New empty `List<Game> Games`, `List<Account> Accounts`, `Dictionary<string,string> GameAccountMappings`; LastScan `DateTime.MinValue`. Setter-based collections may still be null after explicit JSON null; no model invariant enforcement | `src/PenguinLauncher/Models/AppState.cs:6-11` |
| `Game` record | `Id,Name,Platform,InstallPath`, nullable `LaunchUri,CoverImageUrl,BackgroundImageUrl`, mutable-list `AssociatedAccountIds`; `IsInstalled=true` constructor default; `PlatformGameId` init string defaults empty | `src/PenguinLauncher/Models/Game.cs:3-18` |
| `LaunchRequest` record | `GameId`, nullable `AccountId`; no constructor default declared, but missing optional body member can deserialize null | `src/PenguinLauncher/Models/LaunchRequest.cs:3-6` |
| `LaunchResult` record | `Success, Message, AccountSwapped`; exact response body for successful/failed launch | `LaunchRequest.cs:8-12` |
| `ConflictInfo` record | `GameId, GameName, List<Account> AvailableAccounts` | `LaunchRequest.cs:14-18` |
| `Platform` enum | Ordered values Steam=0, Riot=1, Epic=2, EA=3, LinuxNative=4; no explicit numeric assignments/flags | `src/PenguinLauncher/Models/Platform.cs:3-10` |
| Endpoint request records | GameAccountMapping(GameId,AccountId), SwapAccountRequest(AccountId), AddAccountRequest(DisplayName,Platform,nullable PlatformUserId), CaptureSessionRequest(Platform,nullable DisplayName), RenameAccountRequest(AccountId,NewDisplayName) | `src/PenguinLauncher/Endpoints/AccountEndpoints.cs:224-228` |

Records are not deep immutable: AssociatedAccountIds and ConflictInfo.AvailableAccounts are mutable lists. Platform TryParse in endpoints is case-insensitive but has no Enum.IsDefined check. Numeric enum strings, including undefined values, and composite enum-name strings accepted by Enum.TryParse are not rejected at that guard; unsupported parsed values then take no-swapper/false/null paths. Add profile IDs use the **raw supplied platform string lowercased**, not canonical `p.ToString()`, so accepted whitespace/numeric spellings can produce noncanonical IDs. Supplied user IDs are not trimmed, de-duplicated, length-limited, or character-validated at the handler layer. These are static handler observations; vendor implementations may impose additional behavior.

Cross-read storage has its own indented camelCase + string enum options (`src/PenguinLauncher/Services/Storage/JsonStorageService.cs:17-22`), independent from HTTP options. It caches mutable AppState, reads/writes ApplicationData/PenguinLauncher/state.json, and locks each Load/Save separately (`:11-15`, `:24-58`). Handler read-modify-save sequences therefore are **not one storage transaction**; concurrent mapping/rename requests can race/lost-update across separately locked calls. Explicit null collections/corrupt state can throw and be exposed through handler detail. No storage file was opened during this inspection.

## 5. Test infrastructure and actual source inventory

### Counts (static, not execution results)

Programmatic source inspection finds **8 test-bearing files**, **66 annotated test methods**: **35 Facts + 31 Theories**. There are **292 InlineData rows**, plus two MemberData sources with **12 invalid configured-token rows** and **16 invalid authorization rows**. Expansion by those source rows produces **355 potential xUnit cases**, not a fresh test-run/discovery count. The authenticated guard theory internally issues both anonymous and authenticated requests per row; loops do not create additional xUnit cases.

| Test file (under `tests/PenguinLauncher.Tests/`) | Facts | Theories | InlineData rows | MemberData rows | Source-expanded cases | Scope / evidence |
|---|---:|---:|---:|---:|---:|---|
| `Endpoints/AuthenticatedRequestGuardTests.cs` | 0 | 1 | 43 | 0 | 43 | Boundary + actual guards; anonymous 401 before authenticated literal 400; no-store, Bearer challenge, zero swapper calls; `:16-83` |
| `Endpoints/RequestGuardTests.cs` | 1 | 3 | 54 | 0 | 55 | 43 invalid bodies over six routes, one storage sentinel proof, 11 fixture allowlist exclusions; `:13-122` |
| `Fixtures/TemporaryDirectoryTests.cs` | 1 | 0 | 0 | 0 | 1 | Delete owned root while sibling file survives; double Dispose is exercised via using; `:7-21` |
| `Helpers/VdfParserTests.cs` | 4 | 0 | 0 | 0 | 4 | Nested siblings, case-insensitive lookup, missing child, top-level value, supported roundtrip, synthetic ParseFile; `:14-51` |
| `Hosting/ApiSessionPolicyTests.cs` | 9 | 8 | 75 | 28 | 112 | Mode selection, fresh bootstrap/randomness, ignored configured desktop token, nondisclosure, strict token/header/authority/origin/dev configuration; `:12-257` |
| `Hosting/LocalApiBoundaryTests.cs` | 8 | 14 | 103 | 0 | 111 | Synthetic route security, auth/host/origin/fetch metadata/CORS/fallback/static/cache and throwing handlers; `:18-438` |
| `Hosting/LocalApiHostTests.cs` | 8 | 5 | 17 | 0 | 25 | Policy factory, STA/readiness ordering, startup failure, server shutdown/disposal, safe diagnostics, proxy headers, recorded Kestrel config/reload; `:26-328` |
| `Models/JsonContractTests.cs` | 4 | 0 | 0 | 0 | 4 | Explicit serializer contracts for Game, LaunchRequest serialize/deserialize, LaunchResult; `:18-65` |
| **Total** | **35** | **31** | **292** | **28** | **355** | No runner was invoked |

### Fixture mechanics and safety constraints

- **ApiBoundaryFixture** (`Fixtures/ApiBoundaryFixture.cs:24-108`): TestServer, no logging providers, real LocalApiBoundary followed by synthetic exception handler (matching production ordering). It mirrors the 15 application route patterns with synthetic handlers, but does **not** call actual endpoint mappers/services. Counter increments prove whether the synthetic handler ran. Handlers deliberately overwrite Cache-Control with public and Vary with Accept-Encoding to test boundary OnStarting enforcement. Additional synthetic throw/error/static routes and both fallback forms are mapped. Creation catch and normal Dispose dispose client/app. Client BaseAddress is fixed localhost:5100. SendRawAsync copies direct TestServer response headers into HttpResponseMessage, preserving malformed context inputs (`:110-130`).
- **GuardApiFixture** (`Fixtures/GuardApiFixture.cs:36-97`): actual AccountEndpoints and LaunchEndpoints, TestServer, explicit string-enum HTTP options. Constructs JsonStorageService with `RuntimeHelpers.GetUninitializedObject`: constructor and field initializers do not execute, so instance semaphore is null and Load/Save fail at WaitAsync before filesystem I/O. It must never be reused for success/persistence/launch tests. Real aggregate services are manually constructed with zero scanners and one rejecting Steam swapper; no vendor swapper implementations are constructed. Optional boundary is composed before the fixture allowlist. Allowlist admits only exact POST `/api/accounts/map`, `/swap`, `/add`, `/capture`, `/rename`, `/api/launch/`; all other method/path combinations return 404 before body handling. This stricter allowlist, including case/trailing-slash rejection, is fixture isolation, **not production routing**. Client localhost:5100 only when boundary is installed. Catch and Dispose clean up.
- **RejectingAccountSwapper** (`Fixtures/RejectingAccountSwapper.cs:7-26`): implements every IAccountSwapper session operation, counts using Interlocked/Volatile, synchronously throws instead of touching platforms. Reports Steam only. Aggregate GetAllAccountsAsync cross-read catches per-swapper errors, so operation counter is important even if aggregate swallows this synthetic exception.
- **RecordingConnectionListenerFactory** (`Fixtures/RecordingConnectionListenerFactory.cs:7-55`): replaces Kestrel socket transport; ConcurrentQueues record requested endpoints/listeners. Accept waits on TCS until unbound/disposed/cancelled, returns null on cancellation; Unbind/Dispose complete the gate, Dispose records flag. No real accepted connections. AllListenersDisposed is an All predicate and is vacuously true if no listeners exist; host tests separately require exactly two endpoints.
- **TemporaryDirectory** (`Fixtures/TemporaryDirectory.cs:5-59`): GUID N child directly beneath Path.GetTempPath()/PenguinLauncher.Tests; rejects reparse-point parent before choosing a root. Dispose verifies direct ownership/name, rechecks parent, returns if root absent, recursively checks every directory/file for reparse points before recursive deletion. Leaves shared parent in place. No reparse/corruption race tests are present; validation-before-delete can still have a TOCTOU window. Refusal throws rather than silently following a link.

### Test assertion details worth retaining

- Guard rows use JSON `{}`, missing member, empty string, tab/space string, explicit member null, and JSON `null`. Required IDs/display names are asserted using independent literal error strings. They do not include malformed JSON, empty HTTP content, wrong content type, valid IDs proceeding to persistence, route-parameter whitespace, or enumeration success (`RequestGuardTests.cs:13-68`; AuthenticatedRequestGuardTests.cs:16-59).
- Boundary anonymous matrix covers all 15 mirrored routes plus `/api`, `/api/`, unknown/case/double-slash paths and HEAD/PUT/PATCH/OPTIONS. Invalid bodies prove boundary precedes binding, but this matrix does not prove Program registered the boundary (`LocalApiBoundaryTests.cs:18-57`).
- Header matrices include duplicate/malformed credentials, retired desktop token, authority/origin parsing, forwarded-header spoofing, and actual allowed loopback authorities. Foreign Host testing includes a static path too. Fetch metadata tests show cross-site requires explicit Development Origin. CORS tests cover exact allowed methods/header tokens, empty/missing headers, duplicate declarations, ordinary OPTIONS auth, readable 401, and exception-driven 500 preserving Vary/no-store (`LocalApiBoundaryTests.cs:59-438`).
- Host readiness uses a gated synthetic IHostedService and dedicated Windows STA thread, not Photino; the callback must stay on invoking thread and cannot occur before ApplicationStarted. Failure server returns a synthetic bind exception. Resource tests require helper-owned disposal after normal shutdown, cancellation, and startup failure before caller cleanup (`LocalApiHostTests.cs:60-219`).
- Binding config tests use in-memory hostile URLs/endpoints to represent command-line/environment/config sources; they do not modify actual process environment. A host reload token is explicitly fired, while the active empty Kestrel loader remains unchanged; both IPv4/IPv6 endpoint records and listener disposal are asserted (`LocalApiHostTests.cs:275-341`).
- JSON tests assert selected fields only; they do not snapshot all properties, validate enum numeric rejection, assert nullable field omission/inclusion, Account/ConflictInfo/AppState contracts, or deserialize all DTO defaults (`JsonContractTests.cs:18-65`). VDF tests intentionally cover supported values, not parser error/escape/comment/duplicate-key breadth (`VdfParserTests.cs:10-51`).

### Coverage gaps / what cannot be claimed

1. No test calls Program.Main or verifies its full DI/static/exception/native pipeline. Helper/fixture tests can stay green while Program stops calling a helper or changes registration order.
2. No actual endpoint successful account/map/rename/swap/capture/logout/launch or scanner/storage integration tests. Guard fixtures intentionally prohibit those paths. No vendor state mutation/session compatibility assurance.
3. No real HTTP sockets, real raw targets, occupied port startup, malformed HTTP framing, TCP IPv4/IPv6 availability, or host-reload timing under real transport. Recording transport tests are configuration assertions only.
4. Desktop/ScanOnly ownership cleanup is absent in Program and not protected by corresponding disposal tests; ServerOnly disposal is much better covered. No Photino/native runtime smoke test is in assigned code.
5. No transactional concurrent read-modify-save, corrupted/null state, account mapping referential integrity, duplicate/add ID semantics, profile user-ID sanitation, string/numeric platform parse edge, or partial account-enumeration success tests.
6. No full DTO/serializer Program-wiring contract, no Account.SessionBackupPath exposure redaction test, no API exception-message confidentiality test. Startup diagnostics are sanitized, but normal handlers deliberately return exception messages/detail.
7. No frontend-origin real browser smoke, CSP/security-header/TLS behavior, general Origin/fetch metadata protection for non-API content, token expiry/revocation mechanism, or authorization role differentiation.
8. No current dependency resolution/security audit/build/publish verification. Declared package ranges and publish properties alone do not prove a working single-file deliverable or native library compatibility.

## 6. Dependency, solution, and build-file findings

- Application project uses `Microsoft.NET.Sdk.Web`, `net10.0`, `OutputType=WinExe`, implicit usings and nullable enabled; root namespace PenguinLauncher (`src/PenguinLauncher/PenguinLauncher.csproj:1-8`). PublishSingleFile, SelfContained, IncludeNativeLibrariesForSelfExtract, EnableCompressionInSingleFile all true, and suppresses CA1416 platform-compatibility warnings (`:9-14`). No RuntimeIdentifier, explicit Version, lock-file setup, TreatWarningsAsErrors, or frontend build target is declared in this file.
- App dependencies are **floating** Photino.NET `3.*` and YamlDotNet `16.*` (`:17-20`). No claim is made about current resolved versions, advisories, or supported native platforms.
- Test project uses explicit Microsoft.NET.Sdk props/targets imports, net10.0, nullable/implicit usings, IsTestProject true, IsPackable false, GenerateProgramFile false (`tests/PenguinLauncher.Tests/PenguinLauncher.Tests.csproj:1-10`). Pinned Microsoft.NET.Test.Sdk `17.14.1`, xunit `2.9.3`, runner.visualstudio `3.1.5` with PrivateAssets all and standard include-assets set, TestHost `10.0.12`, framework Microsoft.AspNetCore.App, project reference to app (`:11-21`). OutputType Library is set **after** Sdk.targets because test SDK targets otherwise set Exe (`:22-26`). No coverlet, test runsettings, explicit test serialization, or native-fixture dependency exists here.
- Solution contains only backend app and backend tests; both participate in Debug/Release Any CPU. Frontend is not a solution project/build dependency (`PenguinLauncher.sln:5-22`).
- Gitignore excludes node_modules, bin, obj, dist, publish, TestResults, coverage, root worktrees/superpowers/editor state, user/suo files, crash.log, and all *.log (`.gitignore:1-19`). Already tracked logs remain tracked despite ignore rules. No general runtime state or secret-file ignore patterns are declared here; runtime storage is outside repository by cross-read storage default.

## 7. Per-file inspection ledger

Each of the 30 assigned paths is recorded with `inspection:"full-read"` in `hosting-api-tests.coverage.json`, meaningful summary and line anchors. All limitations there denote static-not-executed inspection, not partial source reads. Production files, fixtures, test files, project files, solution, and gitignore are all included. The notes above group related files for durable architectural understanding; the coverage ledger is the authoritative assignment-completeness list.

## 8. Priority follow-up observations (not fixes)

- **High-confidence cleanup gap:** Desktop and ScanOnly Program paths do not explicitly stop/dispose the built app; also invalid policy creation after Build exits through catch without explicit disposal. Server helper does own disposal.
- **High-confidence contract/security distinction:** startup errors are generic, while API handler ProblemDetails and global exception JSON expose raw exception messages; returned Account has unredacted SessionBackupPath metadata.
- **High-confidence validation gaps:** Enum.TryParse without IsDefined; map has no referential integrity; raw platform spelling affects IDs; renamed discovery account is persisted by adding a local record copy. Do not infer a rename necessarily modifies vendor display names.
- **High-confidence test limitation:** 355 cases are source-expanded expectations, not verified passing tests; most boundary routes are synthetic mirrors, and no raw wire target is tested.
- **Readiness/port guarantee:** desktop token delivery follows StartAsync on calling thread; server ready announcement follows StartAsync; Kestrel host configuration is deliberately isolated to localhost:5100.
- **Remaining runtime ambiguity:** OS/native sockets/Photino/publish/dependency resolution and request-target normalization require separate, explicitly authorized testing. This read-only task does not authorize exercising vendor-launcher/account/session actions.
