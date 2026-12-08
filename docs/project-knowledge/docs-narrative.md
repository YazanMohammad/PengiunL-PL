# Penguin Launcher — narrative documentation, design and decision reference

## Scope, method and claim boundaries

Study date: 2026-10-14. Repository: `C:/Users/Yzn/Desktop/project/PengiunL-PL`. Inventory HEAD and freshly read local HEAD agree: `c0c2de3e173683822e872d1e18315db8d00d437f`.

- Covered **80/80 assigned files**, **12,066 decoded lines**, **1,039,872 manifest bytes**. All 80 fresh raw SHA-256 values match the supplied inventory. Coverage modes: **70 full-read**, **10 structured-log-analysis**. Narrative was read in bounded complete batches; raw formatter/tree/audit/test transcripts were traversed end-to-end, with all narrative outside fenced blocks read, all blocks inventoried, diagnostic and dependency totals counted, audit JSON parsed, and failure/result markers examined. These modes are distinguished per file in `docs-narrative.coverage.json`.
- This study executed read-only Git/history, content comparison, hashing and log parsing. **It did not run application tests, builds, formatters, vulnerability network audits, native/browser QA, package publication, vendor operations, or the live app.** Every test/build/audit/QA result below is a **historical record from October 3–4**, not a fresh October 14 execution. The word “fresh” inside original reports describes their contemporary controller runs only.
- Reviewed `git log --all` (40 reachable commits), transition commit scopes, selected authentication/host and review-fix diffs. Repetitive minified generated blob versions were not individually reviewed; commit scopes, reported artifact checks and source changes are the evidence used here.
- Current local refs are `main` and `origin/main` at this HEAD; historical notes describe a then-isolated `improvement/production-hardening` worktree at a different old desktop path. Those handoff/no-merge statements are **historical**, not assertions about today's branch topology. The local annotated `v0.1.0` tag points to HEAD and is dated 2026-10-05 00:21:42 +03:00. **A local tag or remote-tracking ref does not verify an online GitHub release, uploaded ZIP/checksum, download availability, or publication.** No remote release claims were checked.
- Working-tree status remains the pre-existing `?? IDEA.md`; no source/index/branch changes were made. All authored study files reside in scratch.

### Evidence reference convention

Fully qualified repository-relative `path:line` evidence is in the coverage JSON. In the prose below, `...plans/`, `...specs/`, `...roadmap-status.md`, and `...reports/` abbreviate `docs/superpowers/`; bare task/fix filenames within a phase table refer to the immediately identified report subdirectory (`test-infrastructure`, `api-caller-boundary`, or `minimal-dark-ui`). Line numbers refer to the unchanged inspected files, not generated copies.

### README versus IDEA

`IDEA.md` is **not a separate idea/design proposal**: its entire decoded, newline-normalized 271-line text equals the fully read `README.md`. Raw files differ in newline representation and bytes; IDEA is untracked. Treat README as the tracked product/operator narrative, not two independent corroborating sources. Evidence: `README.md:1–271`, `IDEA.md:1–271`, complete equality comparison and inventory tracking/hash fields.

## Product and operator contract

The documented application is a .NET/Photino desktop host serving a React/TypeScript/Vite/Tailwind library, with game discovery, JSON state, platform-specific profile/session adapters, account selection/preflight and vendor launch handoff. Steam, Riot, Epic and EA adapters are present; Linux-native `.desktop` discovery has no dedicated account swapper. Adapter presence is explicitly not certified vendor workflow support. Install hands off to a vendor rather than implementing a standalone installer. Evidence: `README.md:25–51`, `README.md:198–224`.

The local v0.1.0 notes describe a Windows-x64-only experimental unsigned, self-contained .NET ZIP; WebView2 is a separate prerequisite, `wwwroot` must accompany the executable, and no updater/installer/signing/reproducible pipeline is added. The source has no project LICENSE according to README; dependency notices do not license the project itself. These are local documentation claims, not proof of uploaded package contents or operation on a second machine. Evidence: `README.md:53–79`, `README.md:226–240`, `README.md:269`, `docs/releases/v0.1.0.md:12–28`.

**Safety-critical behavior is documented without claiming it fixed:**

- **Play and Install may automatically switch sessions**, even for one associated account without a selection prompt, forcibly stopping clients/games and modifying session files.
- **Logout is immediate without confirmation.** Removal has confirmation but can edit vendor configuration, including Steam `loginusers.vdf`, not just delete an app label/backup.
- Capture success or an Active label does not establish a valid/correct vendor login. Associations/manual profiles do not prove ownership.
- Riot/Epic/EA backups may contain sensitive unencrypted session material. State/cache/backups live under `%APPDATA%\PenguinLauncher`, and adapters can modify vendor files outside it. Removing the extracted executable folder does not undo these changes.
- `--scan-only` omits HTTP and credentials but is **not side-effect-free**: it scans actual clients and can persist state/backups.
- Save work, keep independent backups, use authorized isolated/test profiles, and do not submit unsafe path-like account IDs; containment/rollback remain unfinished.

Evidence: `README.md:89–102`, `README.md:108–124`, `README.md:168`, `README.md:261`, `docs/releases/v0.1.0.md:20–26`. The last commit `c0c2de3` adds/corrects these warnings; it is documentation-only, not a new runtime hardening fix.

## All approved roadmap entries and dispositions

The tracking document contains **17 rows**, all inside an approved overall scope; approval of scope is not blanket approval to implement each architectural project. Its statuses distinguish separate specs/plans, pending short design, deferred work and qualified implemented acceptance. Evidence: `docs/superpowers/roadmap-status.md:8–32`.

| Row | Audit IDs / classification | Documented disposition and important qualification |
|---|---|---|
| 1. Test infrastructure | H7; architectural test/verification interfaces | Implemented and reviewed; historical 64 backend/19 frontend, failure-reporting and isolation acceptance. Not production hardening itself. |
| 2a. Local API caller boundary | C1; architectural capability and host/UI contract, minimal M2 prerequisites | Implemented/reviewed, including final CORS/disposal/reload findings; historical355/90. Native delivery unavailable; broader M2/M3 unresolved. |
| 2b. API exception-response redaction | M3; bounded if existing contract/seams suffice, otherwise architectural | Short design proposed at 2a handoff; **awaiting design approval, no implementation**. Unexpected global/endpoint/failed LaunchResult errors should become generic while validation/status/success contracts remain. Error-decoder behavior not silently altered. |
| 3. Account identifiers / backup containment | C2; persisted identity and reversible migration | **Not started**, pending its own spec/plan. Manual ID/path risks remain. |
| 4. Transactional persistence | H2; storage interface and commit/recovery semantics | **Not started**, pending own spec/plan. Existing JSON files are not a transactional database. |
| 5. Serialized/recoverable session operations | H1,H3,M1; platform coordinator/staged restore/protected backups | **Not started**, pending own spec/plan. Real session mutation concurrency/recovery remains unsafe/unverified. |
| 6a. Account/game referential integrity | H6; bounded if storage update API suffices, otherwise architectural | **Not started**, short design after project4. |
| 6b. Desktop command parsing/process launch | H4; typed launch command replacing shell execution | **Not started**, own spec/plan required. |
| 6c. Steam configuration/deletion semantics | H5; lossless/atomic edits and explicit deletion contract | **Not started**, own spec/plan required. |
| 7. Host lifecycle | M2; readiness/ports/shutdown/credential coordination | **Not started as full project**. 2a only establishes minimum readiness/fixed-loopback bootstrap and restores introduced headless disposal. Dynamic ports, desktop shutdown/recovery remain pending. |
| 8a. Ownership semantics | M4; verified/inferred/unknown data and UI contract | **Not started**, own spec/plan required; associations are not authoritative ownership. |
| 8b. Metadata refresh propagation | M5; lifecycle-owned updates and persistent publication | **Not started**, own spec/plan required. |
| 9a. Frontend tooling advisory remediation | M6 plus Vitest/mocker advisory/encoding deprecation; bounded unless compatibility interfaces grow | **Not started**, compatibility investigation/design pending; required before API/browser/public-mocker serving. |
| 9b. Reproducible release pipeline | M7; pinned tools/clean build/CI/package verification | **Not started**, own spec/plan. Manual release notes/publish instructions do not satisfy it. |
| 10a. Formatting | L1; bounded mechanical isolated commit | **Deferred** until behavior projects are reviewed; 165 residual diagnostics remain recorded. |
| 10b. Responsibility-based extraction | L1; classify actual interfaces per extraction | **Deferred**, evidence-driven; do not split merely because files are large. |
| 10c. Repository hygiene/documentation | L2/missing docs; bounded operational/config work | Baseline/ignore rules established. Tracker still says docs/release cleanup pending, but later README/release commits demonstrably deliver documentation. **Partially advanced; stale row, not proof of full hygiene/release completion.** |

The direction-A dark UI is a separately approved and completed presentation project **not added as a row** to this older roadmap. The tracker introduction/setup statement “only test infrastructure and API scope implemented” is stale after UI/documentation commits; pending security rows remain valid. Evidence: `docs/superpowers/roadmap-status.md:10–12,43–45`, `docs/superpowers/reports/2026-10-04-minimal-dark-ui.md:3–20`, local commits `144854b..a2a6245`, `910e396`, `c0c2de3`.

### Rejected, declined and excluded decisions — do not confuse with rejected roadmap scope

No roadmap row is marked “rejected.” The documents instead reject/defer alternative approaches and exclude unsafe execution:

- Chosen ecosystem xUnit/TestServer/Vitest/Testing Library/jsdom over a custom dependency-free harness; full desktop/browser E2E deferred until controlled release tests. Existing product packages are not upgraded just to add tests (`docs/superpowers/specs/2026-10-03-test-infrastructure-design.md:28–43`).
- Chosen per-process bearer HTTP capability over a native-message transport rewrite; **CORS/origin alone rejected as authentication**. No anonymous escape hatch, JWT/users/roles/TLS/credential database, configurable desktop token or token-discovery endpoint (`docs/superpowers/specs/2026-10-03-api-caller-boundary-design.md:44–66`).
- Forced dependency upgrades, broad formatting, filesystem/DI abstraction, encryption/storage redesign, account migration and route renames excluded from 2a (`...api-caller-boundary-design.md:258–274`).
- Extra UI approval pauses were explicitly superseded by the user's implement-now direction; TDD/worktree/independent review requirements were retained (`...minimal-dark-ui-design.md:5–7`).
- No invented mapping UI for unused `onMapAccount`, no edit to unused Card, and no fabricated separator/scroll-area files. Three desktop standard columns chosen after actual two-column preview was too oversized (`...reports/2026-10-04-minimal-dark-ui.md:20,68`).
- Scratch-cleanup attempts rejected by the then environment before execution; records remained, no alternative deletion. This is a historical tooling refusal, not a source defect (`...reports/2026-10-03-test-infrastructure.md:169–171`, `...reports/2026-10-03-api-caller-boundary.md:180–184`).
- Native smoke intentionally **not run** without verified profile isolation/GUI control; no permission to invoke Main against real scanners/swappers, probe/kill an existing listener, or substitute jsdom as native proof (`...reports/api-caller-boundary/task-5-native-smoke.md:5–23`).

## Design contracts and completed acceptance

### Phase 1 — test infrastructure (October 3)

**Delivered:** solution-discovered net10 xUnit library, parser/DTO characterizations and contained GUID temporary fixture; real endpoint guard TestServer with rejecting swapper; separate Vitest/jsdom configuration, rejecting fetch cleanup and real client/account-selector assertions. Direct test pins were selected compatibly with React18/Vite5 and not as a wholesale runtime upgrade. All228 pre-existing non-root lock entries were identical;96 dev-only entries added. Evidence: `...plans/2026-10-03-test-infrastructure.md:34–59`, `...reports/test-infrastructure/task-3.md:69–79`, local scopes `4ba808b`, `64360c5`, `06f1ca0`.

**Isolation contract:** do not call Program.Main, open Photino, inspect credentials/AppData, scan real installations, start/stop vendor processes, or test successful mutations. Guard storage uses `RuntimeHelpers.GetUninitializedObject` so `_lock` is null and Load/Save fail before I/O. This narrow sentinel is **not an isolated persistence implementation** and must be reviewed/replaced **before storage call ordering changes**. Temporary fixture reparse checks were source-inspected; no adversarial concurrent filesystem replacement or automated reparse creation claim. Evidence: `...reports/test-infrastructure/task-2.md:19–27,73–77`, `...reports/test-infrastructure/task-1.md:114–116`.

**Six acceptance criteria:** (1) meaningful nonzero backend/frontend discovery64/19; (2) both runners fail intentional wrong assertions; (3) existing supported parser/request/UI characterization without runtime edits; (4) credential/process isolation inspected/tested; (5) focused/full/type/build matrix recorded; (6) independent three-task and whole-branch review, no important open findings. Historical Minors: Vitest/mocker advisory and whatwg-encoding deprecation. Evidence: `...reports/2026-10-03-test-infrastructure.md:156–165`, `...reports/test-infrastructure/whole-branch-review.md:8–38`.

Local fresh Git comparison verifies the documented empty production source/config/assets diff between `3c1f2c3` and `06f1ca0`; this is a **fresh scope check**, not rerun test evidence.

### Phase 2a — local API capability boundary (October 3–4)

**Credential/host policy:** desktop generates random32-byte canonical unpadded43-character base64url per process; immutable private bytes, exact single Bearer header and constant-time comparison. Token in initial `#penguin-session=` after successful bind, never query/config asset or VITE variable. Scrub before mounting; present malformed/duplicate fresh fragment clears old session, never revives stored value. Memory plus only `penguin.api.session` sessionStorage supports same-window reload; storage failures may retain current bootstrap in memory, scrub failure permanently fails closed. Restart invalidates old desktop credentials. Same-user malware/debugger/native/trusted-script compromise is **outside** this threat boundary; bearer theft still grants API privileges. Evidence: `...specs/2026-10-03-api-caller-boundary-design.md:44–93`, `...reports/api-caller-boundary/task-3-verification.md:7–13`.

**Modes/listeners:** scan-only precedence and no HTTP credential validation; server-only requires explicit process-environment `PENGUIN_SESSION_TOKEN`; `PENGUIN_DEV_ORIGIN` only server-only+Development, exact HTTP loopback origin explicit non5100 port, no path/query/userinfo/wildcard/trailing slash. Fixed IPv4/IPv6 loopback5100; external URL/Kestrel config and reload cannot broaden it. Final Kestrel PostConfigure replaces loader with empty config/reload disabled; recording transport tests open no sockets. Await bind/readiness before callback, maintain original STA thread; no window/readiness on startup failure. Native tools disabled outside Development, startup diagnostics generic. Headless helper disposal owns success/cancellation/startup-failure cleanup; broader desktop lifecycle remains project7. Evidence: `...specs/2026-10-03-api-caller-boundary-design.md:95–142`, `...reports/api-caller-boundary/task-5-review.md:7–22`, local diffs `91245ba`, `000f0b0`, `a7a8c1b`.

**Enforcement order:** authority check precedes all static/API content; segment-aware case-insensitive `/api` (not `/apiary`); exact matching/explicit dev Origin and fetch metadata; narrowly allowed dev OPTIONS preflight; bearer auth before model binding/service entry; then existing handlers/fallback. Valid preflight GET/POST/DELETE/HEAD with only Authorization/Content-Type may return204 without token and **never execute an endpoint**. Otherwise health/system/unknown/malformed-body/ordinary OPTIONS all authenticate. Failures401 `Authentication required.` plus challenge,403 `Request not allowed.`, unknown authenticated API JSON404 `API endpoint not found.` including dotted paths. API no-store and validated dev CORS restored at response-start, preserve downstream Vary; static caching unchanged. Evidence: `...specs/2026-10-03-api-caller-boundary-design.md:144–186`, `...reports/api-caller-boundary/task-2-review.md:11–17,45–62`, `...reports/api-caller-boundary/final-fix-review.md:5–17`.

**Client/gate:** current capability forcibly merged into headers, caller options cannot remove/replace auth; redirect:error, relative URLs/methods/success decoding preserved. No credential means zero fetch and no data-effects mount. 401 invalidates only originating generation, unmounts effects, never automatically retries mutations. 403 preserves session; late old success/401 cannot resurrect stale state or clear a newer connection, including after body decode. Development password-style entry is development-build-only; production offers relaunch, not anonymous continuation. Evidence: `...specs/2026-10-03-api-caller-boundary-design.md:188–212`, `...reports/api-caller-boundary/task-3-review.md:7–29`, `...reports/api-caller-boundary/task-4-review.md:7–28`, local diffs `9d99d8f`, `698ee42`.

**Five completed tasks:** policy112 focused/176 backend; boundary204 then206 focused325 then327 backend after dotted fallback; client71 focused/79 UI; gate11 focused/90 UI; host22/focused340/backend349. Each independently accepted. Final wave resolves CORS Important and disposal/reload Minors; final historical355 backend/90 UI. Twelve-section spec reconciliation qualifies native bootstrap, wire-header parsing, threat model, pending M3/M2 and seven declined areas. Evidence: `...reports/2026-10-03-api-caller-boundary.md:56–109,165–193`.

### Phase 3 — direction-A minimalist dark UI (October 4)

**Exact visual contract:** background `#101112`, surface `#17191b`, border `#2a2d30`, foreground `#eeefef`, secondary `#a3aaae`, sage `#c9d8ca`, dark sage-action foreground `#1c241e`; existing HSL/Tailwind tokens, flat opaque surfaces, restrained corners, no decorative glass/glow/gradients/pulse/scale. Artwork contrast scrims allowed; actual artwork/fallback, not concept sample art. Existing platform labels/status are not color-only. Evidence: `...specs/2026-10-04-minimal-dark-ui-design.md:9–15`, local `e79350d`, palette characterization `a3984d0`.

**Library/workflow contract:** artwork-led default grid, quiet toolbar/sidebar and current library count, all5 library platforms, all sorts/densities, filtering/deduplication/account targeting/conflicts/preflight retained. Initial80, Load More+100, Show All retained. HeroSpotlight removed; body/Enter/Space and Details open existing inspector; Play/Install separate sibling actions, no duplicate bubbling/launch. Standard3 columns at1024px (4 at1536); compact/spacious still available. List all non-action metadata belongs to details body after review correction. Auth/session, backend, hooks, dependency/config/storage untouched in UI range. Evidence: `...specs/2026-10-04-minimal-dark-ui-design.md:17–35`, `...reports/minimal-dark-ui/task-1-report.md:7–24,85–114`, local `b7849a2`.

**Dialogs/errors/focus:** retain real Radix trap/Escape and workflow callbacks; flat viewport-bounded dialogs, linked labels, fieldsets/selected controls, persistent warnings and busy/error/status semantics. Final controlled-dialog wrapper captures origin before descendant autoFocus, restores connected eligible origin/fallback, respects newer stacked modal and caller prevention; nonmodal handling remains Radix-owned. Operation-tagged errors avoid Capture error in newly opened Add while retaining manager feedback and original timeout. Evidence: `...reports/minimal-dark-ui/final-fix-report.md:13–29`, local `8249b16`.

**Acceptance:** two UI tasks independently accepted; library metadata Important fixed/re-reviewed. Whole-branch review then finds controlled-focus Important plus stale-form error and absent exact-palette coverage Minors, all closed in one fix wave/re-review. Palette already correct, its test is characterization, not behavioral RED. Final historical169 UI/355 backend, tests/types/builds green, original formatter165/npm9 still fail. Qualified acceptance includes **new Minor: unfocused/programmatic DialogTrigger restores previous focus instead of Trigger**; actual installed-Radix focused comparison establishes it, production has no Trigger consumers, controlled app keyboard/nested paths verified. Deferred targeted follow-up, not “perfect primitive compatibility.” Evidence: `...reports/2026-10-04-minimal-dark-ui.md:7–28,66–74`, `...reports/minimal-dark-ui/final-rereview.md:1–26`.

Local fresh Git scopes confirm no backend/auth/client/hooks/manifest edits in `0c6261e..d8cce0d` and no src/test changes after `d8cce0d` through today's HEAD. Again, these are scope checks, not newly run suites.

## Historical red/green evidence and review transitions

| Transition | Actual recorded evidence | Distinction / decision |
|---|---|---|
| Backend test helper | TemporaryDirectory unimplemented RED1 then GREEN1; deliberately wrong VDF expected value1 failed/3 passed then restored4 | Test-helper TDD and runner probe, not a product defect fix (`...reports/test-infrastructure/task-1.md:26–48`). |
| Guard fixture admission | Deny-all43 expected400 got404,12 safety cases pass ->55 focused/64 full green | Test-only admission change, endpoint characterization; ambiguous middleware CS0121 compile failure not RED (`...task-2.md:29–48`). |
| UI isolation/client runner | Missing cleanup/fetch guard RED2/3 ->19 suite; wrong URL1/11 then restored11 | Helper/runner evidence, production unchanged (`...task-3.md:26–34`). |
| Capability policy | Compiling shells6/7 then111/112 fail ->112 focused176 full backend | Intended absent-policy failures; no compiler failure counted (`...reports/api-caller-boundary/task-1-verification.md:5–7,35,258–272`). |
| HTTP enforcement | Anonymous25 fail; expanded99 fail/7 pass; amended direct-header contexts same RED ->106 boundary +43 auth +55 guard=204 | HttpClient normalized malformed headers; fixed fixture to TestServer raw contexts, did not weaken policy. Log named green-boundary actually5 failures/101 pass (`...task-2-verification.md:22–32`). |
| Dotted fallback |1 failed/1 static preservation pass ->206 focused | Nonfile route omitted JSON for unknown.json; fixture API catchall added, carried to Main (`...task-2-review.md:45–62`, commit1b2aa69). |
| Session/client | Session15/17 then27/30 fail ->30; client28/35 fail ->65 combined; supplemental canonical6 cases ->71 | Six passing canonical probes disprove hypothesis, no bug fix/RED claim (`...task-3-verification.md:32–44`). |
| Gate/Main | First unconditional child effect RED1 then final11 fail ->11 green/UI90 | Two ambiguous text selectors and ImportMeta.env test declaration failures resolved as harness/type issues, not intended RED (`...task-4-red.md:5`, `...task-4-debugging.md:5–7`, `...task-4-verification.md:17–25`). |
| Host |21 fail/1 scan-only pass ->22 host/focused340/backend349 | Uri equality ignores fragment: corrected test to compare fragment, no product fix; initial formatter189 includes new test1, fixed to165 (`...task-5-red.md:8`, `...task-5-verification.md:11,187,1420`). |
| Final CORS fix |2 intended fail/1 foreign-origin pass ->117 boundary/proxy green | Response-start restores allowed CORS/additive Vary across handled500; global exception-message redaction deliberately not fixed (`...final-fix-cors-red.md:7,38`, `...final-fix-cors-green.md:7,17`, commita21dcc1). |
| Final headless disposal |3 expected1/actual0 ->25 host pass | Intermediate23 pass/2 provider-disposed test errors diagnosed/adapted, distinct from original intended RED (`...final-fix-disposal-red.md:7`, `...final-fix-disposal-green.md:7,50,64`, commit000f0b0). |
| Reload proof |3 passing characterization cases |150ms timing replaced with active-loader token/key/callback assertions. Initial CS1061 compile issue not RED; production loader already correct (`...final-fix-reload.md:7,17,31`, commita7a8c1b). |
| UI library/theme | Initial15 fail/17 pass; additional semantic/design reds ->41/UI131 | Existing behavior characterization can pass on old code; accessible actions/theme behaviors intentionally changed (`...reports/minimal-dark-ui/task-1-report.md:30–56`). |
| UI metadata |4 metadata failures ->34 focused/UI135 | Moved non-action ownership/status inside existing body control; no API/account semantics changes (`...task-1-report.md:85–114`, commitb7849a2). |
| Dialog presentation |13 fail/19 pass plus menu/tooltip RED2 and platform group RED2 ->33/UI152 | Removed unused Card from requested scope, retained actual account/session tests (`...task-2-report.md:32–63`). |
| Final UI focus/error |14 fail/36 pass ->intermediate4 fail/46 pass ->50 pass, expanded83, full169 | Parent scope misclassified as newer modal diagnosed; palette URL harness failure1/63 not RED; existing correct palette characterized (`...final-fix-report.md:35–127`, commits8249b16,a3984d0). |

Independent reviews usually **read historical outputs without rerunning suites**. The scoped UI re-review is an explicit exception: it runs only the focused actual-Radix compatibility probe, not the full matrix. Its initial missing Module filename/NodeFilter harness attempts failed before behavioral evidence; final probe shows baseline focuses Trigger versus wrapper focuses prior sibling. Evidence: `...reports/minimal-dark-ui/final-rereview.md:9,19–22`.

## Historical verification matrix and tooling debt

| Stage (historical) | Backend / frontend | Types and builds | Formatter / npm audit |
|---|---|---|---|
| Original isolated setup |0 test projects/cases; do **not** call a meaningful suite pass | UI1987 modules and Release0 warnings/errors |233 whitespace,7 affected npm entries (`...roadmap-status.md:49–57`). |
| Test-phase final |64 /19 | Production+test types, UI and Release pass; NuGet none reported, inventory0 |Formatter native2/233; npm native1/9 affected entries6high3moderate (`...reports/test-infrastructure/final-verification.md:20,42,105–145`). |
| API task1 |176 /19 | Pass |233 /9 (`...task-1-verification.md:15–23`). |
| API task2 initial |325 /19 | Pass |233 /9; dotted-fix scope later206 focused (`...task-2-verification.md:51–55,128`). |
| API task3 |327 /79 | Pass |Report records formatter exit1/233, unlike most other native2 records; preserve this capture instead of normalizing it. npm1/9 (`...task-3-verification.md:50–63`). |
| API task4 |327 /90 | Pass |233 /9 (`...task-4-verification.md:3`, `...task-4-dependencies.md:3`). |
| API host task5 |349 /90 | Pass; final formatting-only backend/Release repeats pass |189 initial (Program93/Launch95/new test1), final165 (70/95); audit9 (`...task-5-verification.md:187,1420,1613,1635`). |
| API post-fix controller |355 /90 | Pass; Release0 warnings/errors; inventory0/NuGet none reported |Formatter2/165, npm1/9; generated HTML diff2 then repaired0 (`...final-verification.md:12–23`). |
| Dark UI final controller |355 /169 in9 files | Both types, UI1988 modules, Release0 warnings/errors, bundle syntax and final artifact comparison0 |Formatter2/165, npm1/9; generated-only normalization (`...reports/2026-10-04-minimal-dark-ui.md:34–56`). |

### End-to-end raw Markdown log reconciliation

Ten files are honestly labeled structured-log-analysis in coverage:

- `final-fix-matrix-format.md`: all165 diagnostic rows counted Program70/LaunchManager95; native2. `task-2-format.md` and task4 dependency formatter block:233 (138/95); native2.
- `task-5-verification.md` contains17 fenced blocks. First formatter189 (93/95/new host-test1), final165 (70/95). Aggregate354 represents **two runs**, not354 simultaneous current issues.
- `final-fix-matrix-npm-audit.md`, `task-2-npm-audit.md`, audit blocks in task4 dependency/task5 verification: all JSON parsed;9 affected package entries,6high3moderate, dependencies total324. **Nine affected entries are not nine distinct advisories.** Affected names: `@vitest/mocker`, `braces`, `chokidar`, `esbuild`, `fast-glob`, `micromatch`, `tailwindcss`, `vite`, `vitest`.
- All four dependency-tree blocks have660 content rows and67 UNMET OPTIONAL occurrences; required invalid/unmet errors absent, native0. Optional counts include repeated tree nodes, not a unique installed-package total. Trees are historical inventory, not security clearance.
- `task-4-red.md` and `task-5-red.md`: all fenced blocks, failure names/reasons and terminal result counts examined; intended shell-based failures differentiated from compile/harness diagnostics. Task5 outputs include synthetic test capability literals, not live secrets.

Evidence coordinates and per-file results are recorded in coverage and `docs-narrative.structured-log-index.json`. Advisory IDs appearing in the historical JSON include Vitest/mocker `GHSA-82fw-gwwq-j7x9`, braces stack exhaustion `GHSA-vfj7-8cjw-p6xm`, esbuild dev-origin `GHSA-67mh-4wv8-2f99`, and Vite map traversal/UNC disclosure/Windows fs-deny bypass `GHSA-4w7w-66w2-5vf9`, `GHSA-v6wh-96g9-6wx3`, `GHSA-fx2h-pf6j-xcff`. These are **parsed local historical records**, not revalidated current vulnerability facts or version-upgrade advice.

Seven entries existed in the original repository; two moderate Vitest/mocker entries were added during test infrastructure. All nine stayed unchanged during auth/UI work; calling all nine “pre-branch debt” is inaccurate. Recorded review limits configured exposure to jsdom/api:false/no browser/public mocker, with a historical watch zero-TCP-listener snapshot. This does not remove installed vulnerability or authorize serving those features. NuGet “none reported” is limited to the then configured source/advisory knowledge. Evidence: `...reports/2026-10-03-test-infrastructure.md:96–110`, `...reports/api-caller-boundary/final-verification.md:33–38`.

### Generated output and evidence collector failures

Windows core.autocrlf and Vite reproduced mixed CR/CRCRLF HTML, plus five whitespace-only JS CSS-template lines. Reports preserve initial diff failures, content-equivalent formatting comparisons, scoped normalization and repeated clean checks; **generated code logic was not manually rewritten**. UI final controller fresh build/artifact comparison resolved source-to-committed equivalence only for that source head, not reproducible release pipeline certification. Task5 authenticated bundle scans found no synthetic/configured token names/literals; absence scans supplement source review, not proof against arbitrary future secrets. Evidence: `...reports/2026-10-04-minimal-dark-ui.md:43–54`, `...reports/api-caller-boundary/task-5-verification.md:1651–1670`.

Formatter collector initially counted95 wrapped stderr lines rather than raw165 occurrences; corrected. Final npm collector used a wrong relative path, then absolute-path retry captured actual native1/9. UTF-16LE BOM diagnostic output explicitly decoded to UTF-8. Captured evidence EOF blank whitespace was normalized. These are disclosed **collector/formatting failures**, not fabricated product passes or product bugs. Evidence: `...reports/2026-10-04-minimal-dark-ui.md:48–54`, `...reports/minimal-dark-ui/execution-ledger.md:47`.

## Native QA versus synthetic evidence

**No native QA passed in the assigned narrative.** The API plan's native smoke checkbox marks the allowed unavailable-report outcome, not execution. Photino.NET3.2.3 `SetTemporaryFilesPath` managed source was insufficient to establish native Windows profile/session backing isolation; then available GUI control also unavailable. No Photino instance, Main, real AppData/vendor service, port bind/probe/termination occurred. Initial private fragment load, actual webview sessionStorage/reload, close/reopen, occupied-port before window/readiness remain unverified. Managed tests establish callback URI/readiness/STA/dev-tools policy and throwing-server suppression; jsdom establishes client logic, not native transport. Evidence: `...plans/2026-10-03-api-caller-boundary.md:442–451`, `...reports/api-caller-boundary/task-5-native-smoke.md:5–37`.

**Historical actual browser QA did occur for React UI**, with ignored fixture importing real components/CSS and substituting only synthetic hook/API boundaries, no backend proxy, all mutations rejecting, launch returning preview-only failure. Seven games/two Steam profiles and sample artwork; checked1200x800/640x800 grid/list, missing/long artwork/title/profile cases, toolbar/filter scrolling, details, conflict cancel, Accounts forms/Escape/removal Cancel. It discovered BODY focus at064f297, then verified real finald8cce0d grid/list body and nested Add/Accounts restoration and empty warn/error capture. No account/launch/deletion submitted; no native restart. Evidence: `...reports/minimal-dark-ui/visual-qa.md:3–26`, `...reports/2026-10-04-minimal-dark-ui.md:60–64`.

Limits retained: native Photino appearance/focus/credential delivery/reopen/ports, live screen-reader announcements, exhaustive viewport/account volumes, successful real vendor capture/swap/logout/install/launch, ownership correctness, package operation on another machine, release reproducibility. Synthetic class/semantic and callback tests do not certify these.

## Locally verified Git chronology / source transitions

Fresh `git log --all` shows40 reachable commits, October3 14:38:31 through October5 00:16:05 +03:00. Entire log saved in `docs-narrative.git-log.txt`; selected scopes/diffs retained alongside it.

1. `3c1f2c3` baseline (October3): original source/config/shipped assets and ignore rules. The claim no earlier recoverable snapshot history is a historical setup statement; current reachable history begins here.
2. `daafa50`, `b56a7d5` approved/classified test design/plan, then `4ba808b` core tests, `64360c5` guards, `06f1ca0` frontend harness. Documentation acceptance `0759aa2`; `2e8f83d` cleanup limitation/next design.
3. `65f4ba2`, `dbe3e90`, `0c35b62` API spec/plan/approval. `7279e46` immutable policy/modes; `860257f` HTTP enforcement; `1b2aa69` dotted fallback tests/fixture. Auth not yet integrated into Main at intermediate task2.
4. `9d99d8f` lazy session/forced auth/generation client; `698ee42` initialize-before-render and gate; `91245ba` Main loopback/readiness/native/headless wiring and generic startup diagnostics. Intermediate commits are not release candidates according to plan (`...plans/2026-10-03-api-caller-boundary.md:58–59`).
5. `a21dcc1` response-start CORS; `000f0b0` headless finally DisposeAsync; `a7a8c1b` deterministic reload proof; `19c21a7` fix evidence; `0c6261e` qualified API acceptance. Actual relevant source/test diffs were read, not inferred only from subjects.
6. `144854b` direction-A design/plan; `e79350d` palette/primitives; `aee2d00` library/spotlight removal; `b7849a2` row metadata fix; `b7b87d0` dialogs/forms, `064f297` generated assets.
7. `8249b16` controlled focus and form-error scope; `a3984d0` palette-only characterization; `d8cce0d` final assets; `a2a6245` qualified UI acceptance. Corresponding fix source/tests/palette diffs read; generated versions inspected only by scope/evidence rather than every minified blob.
8. `910e396` README/prerelease notes, `c0c2de3` truthful switching/logout/capture/preflight warnings (October5). Both docs-only, no src/test changes after final UI. Local tag created shortly afterward; no study network lookup confirms release publication.

## Outstanding risks / accurate completion statement

The documentation supports **three qualified completed projects**: safe test infrastructure, authenticated local caller boundary, and minimalist UI. It does **not** support completed whole roadmap, production security, lossless session recovery, native QA or independently verified uploaded release.

Open risks and owning scope remain: C2 identity/backup containment; H2 atomic persistence; H1/H3/M1 serialized/recoverable/protected sessions; H6 mappings; H4 typed command launch; H5 Steam edits/deletion; M3 raw API exception disclosure and decoder robustness; remaining M2 lifecycle/ports; M4 ownership; M5 metadata publication; M6 tooling vulnerabilities; M7 pinned reproducible builds/releases; L1 formatter/extraction; L2 hygiene. Added UI Trigger-focus Minor and guard sentinel source-order dependency are specifically disclosed follow-ups. README release safety warnings mitigate communication, not those implementations. Evidence: `...roadmap-status.md:18–32`, `README.md:261`, `...reports/2026-10-04-minimal-dark-ui.md:64,69–70`, `...reports/2026-10-03-test-infrastructure.md:88–94`.

## Coverage and support artifacts

- `docs-narrative.coverage.json`: exact80-entry array `{path, inspection, summary, evidence, limitations}`; individual `path:line` evidence and historical/scope qualifications, including duplicated IDEA.
- `docs-narrative.structured-log-index.json`: complete block ranges, narrative line indexes, outcome markers and formatter aggregates for10 structured files; main reference above reconciles runs rather than confusing aggregates.
- `docs-narrative.git-log.txt`, `docs-narrative.git-transition-scopes.txt`, `docs-narrative.git-selected-fixes.diff`, five `docs-narrative.git-<commit>.diff` files: read-only local history support, deliberately excluding repetitive minified blobs and voluminous repeated report transcripts.

Repository unchanged; study coverage verified against manifest with no missing/extra/duplicate assigned paths and80/80 source hashes unchanged. No fresh application execution or remote release evidence is claimed.
