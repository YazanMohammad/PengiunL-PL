# Penguin Launcher — saved project knowledge

> **Current working-tree addendum (October 22, 2026 UTC):** account-library syncing, protected storage, API/UI integration and the two original lifecycle follow-ups (nondestructive authorization replacement and bounded generation cleanup) are implemented. The shared storage/publication boundary, startup inventory reconciliation and consistent status/ownership reads are also implemented. Current checks: **497 backend tests**, **239 frontend tests**, both TypeScript configurations, builds and isolated Release publish pass. Scoped independent OpenAI Codex text-only re-review passed with no blocking findings; reviewed source hashes match. Full-repository formatting debt remains; the fresh npm audit completed and reports 13 affected-package entries (4 moderate, 7 high, 2 critical), with no dependency remediation applied. See `docs/project-knowledge/library-sync.md` and `docs/project-knowledge/verification/library-sync/followups/`. This is not native/vendor/security certification. Original findings and coverage counts below remain historical, not a description of every current implementation.

## Snapshot and scope

**Studied October 14, 2026**, at local commit `c0c2de3e173683822e872d1e18315db8d00d437f` (`main`, local `v0.1.0` tag). This is an evidence-backed reference for the existing project, not a claim that its whole hardening roadmap or native/vendor workflows are complete.

Every **239 project-owned files present before this reference was added** has a coverage entry: 4,376,531 bytes and 44,300 raw splitlines. Coverage includes tracked files and the pre-existing untracked `IDEA.md`; no ignored project files were listed at inventory time. All original source hashes remained unchanged.

| Inspection mode | Files | Meaning |
| --- | ---: | --- |
| Full read | 205 | Complete handwritten source, configuration, tests, narrative, and shorter artifacts were read. |
| Structured log analysis | 31 | Complete available log text was traversed and parsed; repetitive compiler/tree/stack traces were not presented as manual line-by-line comprehension. |
| Structured lockfile analysis | 1 | Every dependency record and graph/metadata entry in the complete lockfile was inspected. |
| Generated-artifact analysis | 2 | Complete minified JS/CSS analyzed for syntax, markers, contracts, selectors/tokens and provenance; not a claim to have learned every bundled third-party implementation. |

The coverage validator checked exact path-set equality, no duplicate/missing files, all source hashes, and **3,972 evidence-reference line bounds**. Four historical task-2 log files already contain explicit truncation; omitted original content is unavailable and remains disclosed. Other excerpts lack exact command/exit metadata. `.git` object internals and every historical minified blob version were not individually read; all 40 reachable commit records and relevant implementation/fix transitions were inspected. Installed dependency source internals, private runtime/session data, external vendor documentation, online release assets, and live vendor behavior are outside this repository-reading scope.

## Detailed reference files

All paths below are under `docs/project-knowledge/`:

| File | Contents |
| --- | --- |
| `hosting-api-tests.md` | Startup/DI, modes, Kestrel, API credential/Host/Origin/CORS boundary, all 15 API routes and request/response/error contracts, models/defaults/serialization, backend tests/fixtures, build configuration and coverage gaps. |
| `scanners-storage-launch.md` | Every platform discovery gate/path/manifest/heuristic, Steam ownership/history/metadata, all literal artwork/network templates and 96 title seeds, merge/mapping/cache rules, persistence, preflight/account selection and process dispatch. |
| `swappers-helpers.md` | Complete Steam/Riot/Epic/EA discovery/capture/switch/backup/logout/remove behavior, exact vendor files/processes/registry paths, active-identity semantics, OS limits, process/registry/VDF helper details, partial-failure and recovery risks. |
| `frontend.md` | All components/primitives/props/state, startup and session state machine, every client API wrapper, filtering/deduplication/sorting/pagination, launch/install/account dialogs/focus/theme, tests/tooling, generated assets, and exhaustive 324-package lock inventory. |
| `docs-narrative.md` | Product/development/release guidance, all 17 roadmap dispositions, accepted designs and rejected alternatives, reviews/TDD stages, all 40 reachable commit chronology, historical verification and native-vs-synthetic QA limits. |
| `docs-logs.md` | Exhaustive per-file engineering-log outcomes, commands/exits/counts/diagnostics/advisories, misleading GREEN filenames, original truncation and evidence limitations. |
| `coverage.json` | All 239 file records: path, tracking status, hash, bytes/lines, inspection mode, substantive summary, source evidence, limitations and assigned reference. |
| `inventory.json`, `coverage-validation.json` | Original snapshot and machine-checked coverage/hash/evidence results. |
| `docs-logs.evidence.json`, `docs-narrative.structured-log-index.json` | Detailed parsed historical evidence and block/line index. |
| `verification/2026-10-14/` | Fresh isolated execution commands, native exits, full output, audits, environment and generated-asset comparisons. |
| `git-history.txt`, `git-transition-scopes.txt` | Saved local commit chronology and relevant change scopes. |

The section references accurately describe their individual static inspection limits. The separate fresh checks below were executed by the coordinating agent, so an individual section saying it did not run tests does not contradict the verification record.

## Architecture at a glance

```text
Photino native window (.NET 10 / STA)
  -> localhost:5100 static React UI + initial private fragment
  -> session.initialize -> ApiSessionGate -> GameLibrary/useGames
  -> client bearer-authenticated /api calls
  -> Host/Origin/fetch metadata/preflight/auth boundary
  -> Minimal API endpoint groups
  -> scanner / account swapper / launch-manager services
  -> JSON state + vendor filesystem/registry/process operations
```

- Backend: `src/PenguinLauncher/`; frontend: `src/penguinlauncher-ui/`; backend tests: `tests/PenguinLauncher.Tests/`.
- App uses ASP.NET Core Minimal APIs, Photino.NET, and YamlDotNet; services are registered as singletons. The solution builds backend/app tests only; frontend build is separate.
- Frontend is React 18, TypeScript, Vite 5, Tailwind 3, Radix primitives and Lucide. No Next.js/router/global query cache/cloud-sync service is configured.
- Application declares floating Photino.NET `3.*` and YamlDotNet `16.*`. Fresh restore resolved Photino.NET/Photino.Native `3.2.3` and YamlDotNet `16.3.0`. Frontend lockfile resolves React `18.3.1`, Vite `5.4.21`, TypeScript `5.9.3`, Tailwind `3.4.19`, Vitest `3.2.6`, and jsdom `26.1.0`.
- `npm run build` runs `tsc && vite build`, **empties and replaces** `src/PenguinLauncher/wwwroot`. The desktop app serves that generated UI, not Vite source.
- `IDEA.md` is a complete normalized-text duplicate of README, not a separate product proposal; it was already untracked before this study.

Sources: `src/PenguinLauncher/Program.cs:55-77`, `src/PenguinLauncher/PenguinLauncher.csproj:1-20`, `src/penguinlauncher-ui/package.json:6-40`, `src/penguinlauncher-ui/vite.config.ts:4-13`; fresh dependency assets are recorded in the verification reference.

## Critical runtime contracts

### Modes and authenticated local API

- Exact `--scan-only` flag wins over `--server-only`; default mode opens the native window. **Scan-only is not a safe dry run:** it calls real discovery and can write state/session backups and schedule metadata requests.
- Server-only requires `PENGUIN_SESSION_TOKEN`; desktop generates a new random credential. Canonical encoding is 32 random bytes as 43 unpadded base64url characters.
- Kestrel is forced to IPv4/IPv6 loopback port `5100`, ignoring ordinary URL/configured listener overrides and isolating configuration reload. Desktop bootstrap follows successful startup on the original calling STA thread.
- All `/api` endpoint requests, including health/system and unknown routes, authenticate. Static content is anonymous but still requires allowed Host authority. API responses are no-store. A narrowly validated Development preflight is the only tokenless API-path response exception and never executes an endpoint.
- Development origin is accepted only in server-only Development mode and must be one exact loopback HTTP origin with explicit non-5100 port. No CORS wildcard/cookie authentication/discovery endpoint exists.
- UI removes `#penguin-session=...` before mounting data effects; holds the token privately in memory and owned sessionStorage key `penguin.api.session`. Malformed fresh fragments do not revive old storage. `401` invalidates only its originating generation; late responses cannot overwrite a replacement session. Mutations are not automatically retried.
- Headless host owns disposal in finally. Desktop/ScanOnly lack explicit app cleanup. API exceptions still expose exception messages even though startup diagnostics are generic.

Sources: `src/PenguinLauncher/Hosting/LaunchMode.cs:7`, `src/PenguinLauncher/Hosting/LocalApiHost.cs:12-47`, `src/PenguinLauncher/Hosting/LocalApiBoundary.cs:7-111`, `src/PenguinLauncher/Hosting/ApiSessionPolicy.cs:21-129`, `src/PenguinLauncher/Program.cs:83-119`, `src/penguinlauncher-ui/src/api/session.ts:16-93`, `src/penguinlauncher-ui/src/api/client.ts:6-56`.

### Discovery, ownership and persistence

- Scanner adapters: Steam, Riot, Epic, EA, LinuxNative `.desktop`. Swappers: Steam, Riot, Epic, EA; no LinuxNative swapper. Adapter presence is not verified vendor compatibility.
- Steam local ticket **keys** and app history are heuristics, not actual signature/entitlement verification. Non-Steam enrichment associates every available same-platform account with each game; it can broaden Epic per-profile cache associations.
- `GetGamesAsync` returns a nonempty persisted library indefinitely; no freshness expiration. Missing-title resolution updates only metadata cache, not existing persisted Game names.
- JSON state is mutable and saved directly to `%APPDATA%/PenguinLauncher/state.json`. Individual Load/Save calls lock, but whole load–modify–save transactions do not. Writes are non-atomic; malformed state propagates instead of automatic recovery.
- Metadata cache is `%APPDATA%/PenguinLauncher/steam_app_names.json`; Riot/Epic/EA session snapshots are `%APPDATA%/PenguinLauncher/backups/<platform>/<account-id>/`. Account enumeration can initialize records and copy session material even in GET/preflight flows.

Sources: `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs:87-152`, `src/PenguinLauncher/Services/GameScanner/SteamGameScanner.cs:209-239`, `src/PenguinLauncher/Services/GameScanner/SteamMetadataService.cs:159-236`, `src/PenguinLauncher/Services/Storage/JsonStorageService.cs:11-61`.

### Launch and account-session mutations

- Account target precedence: explicit request -> saved game mapping -> associated candidates. Invalid/missing explicit/mapped IDs do not trigger owner fallback; cross-platform/non-owner target selections are not rejected.
- Play and Install share launch orchestration and can automatically swap sessions, including one-owner cases without a modal. Install hands off to a vendor client; no independent install engine exists.
- Switching forcibly stops named process trees and modifies vendor files. Riot also stops game processes. Swap/capture success and stored Active flags do not verify the authenticated vendor identity.
- Backup IDs are not path-contained/validated; backups are unencrypted, may be incomplete/stale, and restoration is not transactional. Do not use live sessions as test fixtures.
- Steam edits/re-writes `loginusers.vdf` through a minimal lossy parser with no backup. Steam removal can edit vendor data, not merely app metadata.
- Logout is immediate without UI confirmation and can delete/change session files. Delete has confirmation but does not promise rollback or secure erasure.
- `exec://` passes commands to a shell. A non-null helper Process is treated as launch success; it does not prove game readiness or successful authentication.

Sources: `src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs:109-203`, `src/PenguinLauncher/Helpers/ProcessHelper.cs:57-127`, `src/PenguinLauncher/Services/AccountSwapper/SteamAccountSwapper.cs:118-328`, `src/PenguinLauncher/Services/AccountSwapper/RiotAccountSwapper.cs:123-204`, `README.md:89-118`; precise platform behavior is in `swappers-helpers.md`.

### UI behavior and identified follow-ups

- Defaults: grid, standard density, name ascending, all platform/account/install filters. Client-side pagination is 80 initially, +100 Load More, then Show All; no server paging/virtualization or preference persistence.
- Approved palette: background `#101112`, surface `#17191b`, border `#2a2d30`, text `#eeefef`, secondary `#a3aaae`, primary sage `#c9d8ca`, action foreground `#1c241e`.
- Explicit account filter affects launch targeting. Card/list details bodies and persistent Play/Install/Details buttons are separate interactive controls. Account manager owns nested Add/Capture/Rename/Delete dialogs; controlled focus restoration and action-specific errors were reviewed/fixed.
- Source follow-ups: account-filter memo omits accounts dependency; successful rescan can retain an old error; mapping API/callback exists but details exposes no mapping UI; details association lookup uses different case semantics; timers and concurrent busy/launch states can race; Button.asChild is declared but ignored; some animation classes lack compiled definitions; runtime response shapes/business success flags are not consistently validated.

Sources: `src/penguinlauncher-ui/src/components/GameLibrary.tsx:16-49,119-160,455-481`, `src/penguinlauncher-ui/src/hooks/useGames.ts:44-69`, `src/penguinlauncher-ui/src/components/GameDetailsModal.tsx:14-35`, `src/penguinlauncher-ui/src/components/ui/button.tsx:47-57`, `src/penguinlauncher-ui/src/index.css:5-31`; detailed props/flows/tests are in `frontend.md`.

## Fresh verification — October 14, 2026

Executed against an exact source copy in Hermes scratch, **not** the working repository. Dependencies/build output stayed in that copy; no application startup, real discovery, vendor session operation, listener probe or native window was invoked. npm lifecycle scripts were disabled during install; platform packages supported the tests/build without approval escalation.

Environment: Windows x64; .NET SDK `10.0.401`; Node `24.20.0`; npm `11.19.0`. Exact commands, start timestamps, full logs, native exits and audit payloads are retained in `verification/2026-10-14/`.

| Check | Fresh result |
| --- | --- |
| `dotnet restore PenguinLauncher.sln` | Exit 0 |
| `dotnet test PenguinLauncher.sln --no-restore --verbosity minimal` | Exit 0; **355 passed**, 0 failed/skipped |
| `dotnet build PenguinLauncher.sln -c Release --no-restore --verbosity minimal` | Exit 0; 0 warnings/errors |
| `dotnet format PenguinLauncher.sln --verify-no-changes --no-restore --verbosity minimal` | **Exit 2; 165 WHITESPACE diagnostics**: Program 70, LaunchManager 95 |
| `dotnet list PenguinLauncher.sln package --vulnerable --include-transitive --format json` | Exit 0; no vulnerable package entries reported by configured source |
| `npm ci --ignore-scripts --no-fund` | Exit 0 |
| `npm test` | Exit 0; **169 passed in 9 files** |
| `npm run typecheck` | Exit 0; production + test configurations |
| `npm run build` | Exit 0; 1,988 modules, expected JS/CSS artifact names |
| `npm audit --json` | **Exit 1; 13 affected-package entries**: 4 moderate, 7 high, 2 critical; **10 unique advisory URLs** |

Historical docs report nine affected npm package entries; the fresh advisory response now reports thirteen. These are affected-package entries including dependency propagation, **not thirteen independent vulnerabilities** or proof of reachable production exploits. No dependency upgrade/fix was applied. The raw audit and exact timestamp are saved; audit results can change later.

Fresh generated JS/CSS/HTML were **not byte-identical** to committed assets. All three matched after line-ending, trailing-whitespace and blank-line normalization; observed differences were newline/blank-line and whitespace-only bundled template lines. This limited comparison is not a reproducible-build guarantee or proof of arbitrary JavaScript equivalence under whitespace rewriting. Original wwwroot was not replaced.

Automated test passes do not validate Photino/native bootstrap/reload/focus/occupied-port behavior, actual socket/raw-request normalization, live vendor credentials or recovery, external metadata/artwork availability, published package operation on another machine, remote release upload, or whole-application security. The boundary fixtures deliberately mirror many routes synthetically, and mutation guards deliberately fail before real storage/vendor I/O.

## Roadmap and working conventions

Qualified completed phases: **test infrastructure**, **authenticated local API caller boundary**, **minimal dark UI**. README/release guidance followed. The older roadmap introduction/documentation row lag those later changes; its remaining security/recovery rows still apply.

Unfinished: exception-response redaction (proposed, awaiting approval), safe account IDs/backup containment, transactional persistence, serialized recoverable/protected sessions, referential integrity, typed desktop command launch, lossless Steam edits/deletion, full host lifecycle/dynamic ports, explicit ownership confidence, metadata refresh publication, dependency advisory remediation, pinned reproducible CI/release pipeline. Formatting and responsibility-based extraction are deferred. An unused DialogTrigger focus-compatibility Minor remains disclosed.

Before changing behavior, read the relevant saved reference **and current source**, then the owning spec/plan/roadmap. Existing convention requires intended regression RED, minimal GREEN fix, focused/full tests and applicable type/build gates, independent review/fix/re-review, and honest residual failures. Architectural scope approval is not blanket approval to implement every pending design. The guard fixture uses an uninitialized storage sentinel; changing storage call ordering requires re-evaluating its isolation before running tests.

Keep private tokens, AppData state, vendor/session files, backups, and crash contents out of repository notes/bug reports. Do not run Main, `--scan-only`, captures/swaps/logout/launch merely to inspect this code. New live/native testing needs an explicit isolation and authorization boundary. Do not commit or push this reference without user direction.

## Maintenance

This reference describes the captured commit and initial working files, not all future revisions. After changes, compare Git status/HEAD and affected source hashes to coverage; re-read changed areas and update both reference and evidence. Re-run isolated verification when making fresh pass/security claims. The new knowledge documents themselves are not part of the original 239-file coverage claim.
