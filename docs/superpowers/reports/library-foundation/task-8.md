# Task 8: React library evidence and safe explicit sync

Status: implemented and verified; controller browser gate complete; ready for controller-owned independent task review.
Date: 2026-10-05
Worktree: C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation
Branch: feature/library-foundation
Base: bda6e534a458be5dd91891eac377ee442f5637e6

## Scope and implementation

Applied the approved architectural spec as UI integration. Read the exact Task 8 brief first, shared task-context/global constraints and DTOs, relevant approved API/UI/launch/acceptance spec, full implementer template, brainstorming/TDD/writing-good-tests/systematic-debugging/verification instructions. No whole implementation plan, helper, subagent, reviewer, backend policy, production provider, native runtime, vendor data, or dependency change.

- Required Game installationStatus/memberships/canPlay/canInstall and camelCase library DTOs mirror the backend. Synthetic builders explicitly supply evidence; no missing-field ownership defaults.
- The client implements all five authenticated library routes, encoded opaque path IDs, and optional AbortSignal. Existing session-generation assertions and authentication/redirect behavior remain intact.
- Shared helpers own membership, automatic selection, installation labels, and action flags across library counts/filtering, grid, list, details, sidebar counters, and the narrowly approved accounts modal count.
- Associated IDs, platform matches, inferred evidence, and launch preferences never establish ownership. Same-platform existing profiles with authenticated/cache membership are display owners. CanAutoSelect controls automatic candidates, not explicit cached target availability.
- Unknown is visible in All and excluded from both known installation filters, with disabled Unavailable action. NotInstalled without CanInstall is labeled Not installed, rather than Ready. Known Installed without CanPlay also has no action.
- Disconnected cached owners stay visible, have cached membership labels, and never advertise Switch & Play/automatic fallback. Details allow explicit Play as Alice/Bob for valid cached owners; backend launch-policy parity is preserved.
- The existing map callback is available as Launch preference — not ownership only for unverified known Installed/CanPlay same-platform profiles. No saved/current preference is claimed: the DTO/read API has no preferred-account field. Saving it does not rescan or promote evidence.
- useGames reads passive library accounts, preserves cached titles/profiles on read failures, ignores old generations and superseded requests, and aborts requests on unmount/session changes. Local rescan remains explicit and separate from sync.
- useLibrarySync has no implicit POST on mount, StrictMode, account, or session changes. An explicit operation polls with a one-shot 1000 ms timer scheduled after the preceding response; no overlaps. Synchronous busy ownership rejects repeated sync clicks. Scope, generation, account, AbortController, and operation identity ownership reject obsolete results. Success invokes exactly one committed refresh; failure/cancellation stops polling and keeps cache. Disconnect cancels old work and refreshes the retained projection.
- Accessible status labels cover all six source values, last-success time, busy controls, unavailable/unconnected sync, safe cache-preserving errors, and honest provider explanation with no vendor Connect/sign-in/token UI.
- Existing search, grid/list, density, sorting, pagination, Linux navigation, keyboard details, focus restoration, and launch arguments remain covered.

Controller-approved file-map refinement: self-review found the reachable AccountsManagerModal still counted associated IDs and empty same-platform fallback. Controller authorized only its shared-helper import/accountGames predicate plus a real DialogPresentation regression, retaining capture/delete/swap workflows.

Controller browser finding: Unknown/CanPlayfalse details correctly disabled actions but still promised an active-session launch in zero-owner guidance. Regression tests now restrict that claim to unverified known Installed/CanPlay games. Other zero-owner details state ownership is unverified.

## TDD evidence

All npm commands below ran in src/penguinlauncher-ui. Native exits were captured immediately as $taskExit = $LASTEXITCODE; exit $taskExit.

1. Initial existing-components behavioral RED:
   npm test -- tests/components/GameLibrary.test.tsx tests/components/LibraryControls.test.tsx --reporter=dot
   Exit 1; 12 failed, 43 passed, 55 total; 2 failed files.
   Concrete failures: UnknownOwnerNotCountedForSamePlatformAccount received Alice count 1 rather than 0; UnknownInstallationAppearsOnlyInAll received Ready1 rather than Ready0; GridAndListDoNotDisplayInventedOwner found Shared: Alice, Bob / 2 Accounts; UnknownInstallHasNoInstallAction lacked Installation unknown and still rendered install actions; disconnected cases advertised automatic swapping; explicit cached selection/preference UI was missing.
   GREEN after shared integration: same two files plus tests/lib/library.test.ts, exit 0, 63/63 in 3 files.
   One existing metadata test failed because its literal Alice text intentionally became Library membership: Alice. Inspected DOM/diff, updated that presentation locator, retaining its original details callback assertions. No behavioral regression was suppressed.

2. New helper module first run:
   npm test -- tests/lib/library.test.ts --reporter=dot
   Exit 1, missing module import, no tests collected. This is scaffolding evidence only, not behavioral RED. The shared component RED above covers the helpers' ownership/action behavior; direct helper characterization covers legacy/inferred evidence, both trusted kinds, cached-vs-auto distinction, and all installation/action combinations.

3. Client and hook:
   npm test -- tests/hooks/useLibrarySync.test.tsx tests/api/client.test.ts --reporter=dot
   Initial exit 1: missing hook import (no hook tests collected) and 6 missing client functions; 35 existing client tests passed. Missing import/functions are separately labeled interface/scaffolding evidence.
   Added only the no-op hook contract skeleton after client implementation; reran same command.
   Behavioral RED exit 1: 10 hook failures, 42 passed, 52 total. SyncPollsUntilSuccessThenRefreshesOnce received busy false instead of true; explicit POST count was 0; account status was missing; unmount/session/disconnect cleanup and terminal refresh/errors were absent. Unsupported no-POST was already correct characterization, never broken to manufacture RED.
   GREEN same command: exit 0, 52/52 in 2 files.
   Tests: SyncPollsUntilSuccessThenRefreshesOnce, PollingNeverOverlapsAndRepeatedClicksDoNotDuplicateSync, UnmountAbortsAndStopsPolling, AccountSwitchIgnoresOldCompletion, ApiSessionRotationIgnoresOldResults, StrictModeDoesNotDuplicateSync, failed/cancelled terminal cases, DisconnectCancelsOldCompletionAndRefreshesCachedProjection, UnsupportedStatusCannotStartSync, PollingErrorStopsAndPreservesCachedStatus.

4. Passive cache hook/status presentation:
   npm test -- tests/hooks/useGames.test.tsx tests/components/LibrarySyncStatus.test.tsx --reporter=dot
   RED exit 1: 14 failed. Passive account read count was 0; cached titles already remained (characterization), but refresh error lacked cached-library explanation; latest refresh was overwritten by an older result; status skeleton had no accessible presentation/controls. The initial late-account test could not resolve the not-yet-used passive boundary; its complete lifecycle assertions passed after implementation.
   GREEN with sync hook/client files included: exit 0, 66/66 in 4 files.
   Tests include LibraryReadUsesPassiveAccountsOnly, FailedRefreshKeepsRenderedLibrary, SessionRotationIgnoresLateGamesAndPassiveAccounts, LatestRefreshWinsAndUnmountAborts, ProviderUnavailableHasExplanationNotConnectButton, six source labels, explicit/busy controls, accessible error and disconnect, unconnected guards.

5. Real library status integration:
   npm test -- tests/components/GameLibrary.test.tsx --reporter=dot
   RED exit 1: AccountStatusAndFailedRefreshKeepTitlesAndNavigationUsable missing alert; 1 failed/31 passed.
   GREEN component pair exit 0: 56/56. Existing navigation/sort/pagination remain characterization.

6. No invented null-status evidence:
   npm test -- tests/components/LibrarySyncStatus.test.tsx --reporter=dot
   RED exit 1: 1 failed/10 passed; null status said Local only - ownership unverified, falsely inventing source evidence.
   GREEN exit 0: 11/11; neutral select-account guidance.

7. Approved reachable account-modal count refinement:
   npm test -- tests/components/DialogPresentation.test.tsx --reporter=dot
   RED exit 1: 1 failed/23 passed. AccountManagerCountsOnlyMembershipEvidence could not find literal 1 game (the fallback counted 4 games). Fixtures independently contain inferred, empty, mapped-like association hints and one trusted Alice membership with empty legacy associations. Expected Alice1/Bob0 and only genuine game preview.
   GREEN same command exit 0: 24/24.

8. Browser-discovered unavailable session guidance:
   npm test -- tests/components/LibraryControls.test.tsx --reporter=dot
   RED exit 1: 4 failed/24 passed. Three behavioral cases (Unknown, NotInstalled, Installed without CanPlay/no launch metadata) found No specific user profile recorded. Active launcher session will be used. The fourth failure was a can-vs-will copy expectation for already-allowed known installed current-session behavior, not independent behavioral RED.
   GREEN:
   npm test -- tests/components/LibraryControls.test.tsx tests/components/DialogPresentation.test.tsx --reporter=dot
   Exit 0: 52/52 in 2 files. Unknown/unavailable no-session promise and enabled unverified known-installed current-session action are covered.

Required focused GREEN:
npm test -- tests/hooks/useLibrarySync.test.tsx tests/components/LibrarySyncStatus.test.tsx tests/lib/library.test.ts tests/api/client.test.ts --reporter=dot
Exit 0: 71/71 in 4 files.

## Final full matrix after last behavioral correction

| Working directory | Exact command | Exit | Result |
| --- | --- | --- | --- |
| Root | dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | 0 | 681 passed, 0 failed/skipped |
| UI | npm test -- --reporter=dot | 0 | 228 passed, 13 files; no warnings/errors |
| UI | npm run typecheck | 0 | production and test TypeScript projects |
| UI | npm run build | 0 | tsc + Vite; 1991 modules; fresh matching CZEZt3TH/QBSyK8ab assets |
| Root | dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | 0 | 0 warnings, 0 errors |
| Root | dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | 2 | 70 WHITESPACE diagnostics, all unchanged Program.cs; 0 other files |
| Root | dotnet format PenguinLauncher.sln --verify-no-changes --include src/penguinlauncher-ui --verbosity minimal | 0 | no .NET changes; applicable-file check is intentionally a no-op for TS/TSX |
| Root | git diff --check | 0 | final working source/report/generated format-only normalization clean |
| Root | git diff --cached --check | 0 | focused 27-file staging, including new assets/tests/report, clean |

Latest final test output: Passed! Failed: 0, Passed: 681, Skipped: 0, Total: 681. UI Test Files 13 passed (13), Tests 228 passed (228). Release Build succeeded, 0 Warning(s), 0 Error(s). Formatter explicitly counted Native exit=2; WHITESPACE diagnostics=70; Other files=0.

Prior controller-reviewed Task 7 baseline: backend 681, UI 169, full formatter native exit 2 with 70 unchanged Program diagnostics. No unrelated whitespace fixes or npm advisory remediation. Nine existing advisories remain; no dependency installation or new audit claim. Interim full runs 222, 223, and 224 passed before later added regressions; final count is 228.

## Generated production assets and format-only drift

Fresh Vite build replaces obsolete tracked index-B_76knR7.js/index-npkNKYyz.css with index-CZEZt3TH.js/index-QBSyK8ab.css and updates index.html links. No old HEAD bundle content was restored. The new bundle includes the actual new hook/helpers/status/modal code.

Initial git diff --check exit 2 showed raw CR characters in generated HTML. New JS also contains five whitespace-only lines inside the dependency's injected CSS template between complete rule blocks (right/margin-right/body selectors). Inspected bounded contexts and proved only ten spaces on these five blank lines are normalized; newline separation remains, preserving CSS parsing. Production JS executable statements and all non-whitespace text are unchanged. HTML normalization removes only raw CR, retaining markup and current asset links.

Final CZEZt3TH artifact normalization independently removed 15 raw HTML CR and 10 JS spaces on 5 blank CSS-template lines; verified all non-whitespace JS text identical and working diff check exit 0. Previous QjZih2QC content was not reused. Current matching HTML links retain CZEZt3TH/QBSyK8ab names. Normalized JS SHA256: 9CE92E42C1D69B33EB972211A0B29D18019DA8B70DA61E331FAC5F2033FE92FA. CSS SHA256: 291372A8E0A2B4DE39606B28E5C447FC95DBBD09263FAE41B4E9D4FE6057139C. This format-only adjustment changes ten string-whitespace bytes and is reported explicitly; it is not a byte-identical Vite output or an old-bundle rollback. git diff --numstat -- src/PenguinLauncher/Program.cs has no output.

## Synthetic browser preview and visual evidence

Preview URL: http://127.0.0.1:5188/
Direct app: http://127.0.0.1:5188/app?scenario=disconnected
Server owner: task agent, exec session 24439; stopped after controller gate by Ctrl+C through write_stdin (interrupted process exit1). Get-NetTCPConnection confirmed no listening connection on5188. Only the owned node helper was stopped; fixtures remain available for a controlled restart.
Server: .superpowers/sdd/2026-10-05-library-foundation/task-8-preview/server.mjs
Fixtures: sibling fixtures.js. Both ignored controller-local artifacts, outside production source/bundle.
The server binds only 127.0.0.1 and serves the freshly built wwwroot plus preview-only fixture injection. Every API request is intercepted with synthetic data, including safe no-native launch rejection. No personal backend, AppData/vendor files, real vendor credentials/session/process/game, or native Photino execution.

Wrapper scenario selector and explicit Desktop1280/Narrow390 buttons frame the actual production bundle. Eighty-five synthetic titles cover unverified local/preference, shared cached Alice/Bob, unavailable drive Unknown, validated install, unavailable install, Epic, pagination. Scenarios: provider_unavailable, local_only, cached, syncing, refresh_failed, disconnected, success. Select Alice/Bob to inspect source and last success; use grid/list/details/search/sort/load more. refresh_failed explicit sync returns running then failed after two 1000 ms polls and retains titles; success succeeds. Passive syncing has disabled controls and no automatic polling.

Implemented browser artifacts and HTTP200 availability are verified. The controller completed Chrome browser automation on latest CZEZt3TH through the synthetic wrapper with Desktop1280x900 and Narrow390x900 content. Screenshots were captured in the tool transcript; no persisted PNG path was claimed. Browser-only review does not verify native Photino/vendor compatibility.

Actual controller observations:

- Desktop dark grid/filter/status readable; narrow header/search/filter/status/card/list/details fit without observed horizontal clipping.
- Alice30/Bob1/Epic1 strict counts; manager dialog confirmed the same30/1/1 after the scoped fix.
- Unavailable provider account displayed explanation, last success, disabled Sync, and no Connect.
- Unknown Unavailable drive card/dialog showed Installation unknown and disabled Unavailable. Latest corrected paragraph: No verified user profile recorded. Account ownership is unverified. No promised session use.
- Unverified local title narrow details had zero owners and same-platform Prefer Alice/Prefer Bob under Launch preference — not ownership, no Epic preference and no saved preference claim.
- Disconnected Bob view had one shared cached card, Cached membership Alice/Bob and Play rather than Switch & Play; details explicitly enabled Play as Alice/Bob, with disabled Sync.
- List Load More80 to85 verified. Name Z-A started Validated install/Unverified local/Unavailable drive/Shared cached; search drive showed one actual Unknown result. Sorted narrow list rows/controls were readable.
- Explicit refresh_failed click showed disabled Syncing, then visible alert/refresh-failed cached status, count30 before and after, and last success present.
- Explicit success click showed Syncing, then Cached library and restored status controls/30 titles. No timestamp-change claim: fixture keeps fixed last success.
- Browser warning/error log read was empty with limit20. No real Play/swap/capture/delete/native/vendor action. Preview tab closed; wrapper resizing only, no viewport override.

The earlier Unknown session-promise finding was fixed with behavioral RED/GREEN and this latest bundle rechecked. StrictMode/abort/no-implicit-POST guarantees come from tests, not invented browser request counters. Browser gate is not final whole-branch approval; independent review remains controller-owned.

## Changed files and self-review

Source: types/index.ts; api/client.ts; hooks/useGames.ts; new hooks/useLibrarySync.ts; new lib/library.ts; components/GameLibrary.tsx, GameCard.tsx, GameListItem.tsx, GameDetailsModal.tsx, Sidebar.tsx, narrowly approved AccountsManagerModal.tsx; new LibrarySyncStatus.tsx.
Tests: existing api/client.test.ts, components/GameLibrary.test.tsx, LibraryControls.test.tsx, DialogPresentation.test.tsx, ApiSessionGate.test.tsx; new hooks/useGames.test.tsx, hooks/useLibrarySync.test.tsx, components/LibrarySyncStatus.test.tsx, lib/library.test.ts.
Generated: fresh matching wwwroot/index.html and current JS/CSS, removal of obsolete assets.
Evidence: this durable report plus matching ignored .superpowers/sdd/2026-10-05-library-foundation/task-8-report.md; ignored preview fixtures/server.

Self-reviewed diff and new files for no platform fallback, no inferred owner, casing parity with backend app-account IDs, stale display vs explicit target distinction, action flags, cache/error retention, timers and abort cleanup, immediate busy guard, generation checks after all async work, current callback ownership, no polling before explicit POST, type fixtures, preservation of navigation/accessibility, and production-only provider absence. Existing GameLibrary remains sizeable; no structural refactor was introduced.

Remaining limits: providers intentionally empty in production; synthetic tests/preview do not prove real vendor support, license/session restoration, native launch, or Photino runtime. No preferred-account read state exists, so the preference section offers saving without claiming current selection. Independent review remains controller-owned. Task 5 deferred status-read/concurrent-success race remains for final triage and was not modified. Full formatter baseline remains nonzero.

Commit subject: feat: show account library evidence and offline sync status
No global git configuration, merge, push, release, or native runtime smoke.

## Fix round 1: connected first sync (review Important)

Base: 8c7d3a15e5243cb03f049404990250a9b7e049e7. Verified review against LibrarySyncCoordinator.cs274–280: connected supported binding can have source local_only and canSync true before any successful sync. The UI wrongly treated source as a connection/capability restriction. LibrarySyncStatus now uses status.canSync exclusively; no hook/backend/provider changes and no passive-sync Minor work.

RED: npm test -- tests/components/LibrarySyncStatus.test.tsx --reporter=dot, UI directory, exit1, 1 failed/11 passed. ConnectedLocalOnlyAccountCanStartItsFirstSyncWithoutSuccessTimestamp received a disabled button at expect(...).toBeEnabled(); fixture has local_only, canSync true, lastSuccessAt null. It also checks no timestamp/no implicit callback and explicit click once.
GREEN: npm test -- tests/components/LibrarySyncStatus.test.tsx tests/hooks/useLibrarySync.test.tsx --reporter=dot, exit0, 23/23 in2 files.
Process correction: the first attempted RED command yielded a running session and I edited the guard before waiting for its completion, so that initial run passed. Detected this, restored the original guard, completed the actual failing RED above, then reapplied the minimal correction and verified GREEN. The initial run is not mislabeled as RED evidence.

Verification in this phase, with immediate native exit capture:
- Root dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal: exit0, 681 passed/0 failed/skipped.
- UI npm test -- --reporter=dot: exit1, all229 tests/13files passed BUT 1 unhandled ReferenceError window is not defined at GameLibrary.tsx162, its old4500ms toast callback ran after jsdom environment teardown. This is a genuine resource-lifecycle defect, not a green run or dismissed baseline.
- UI npm run typecheck: exit0.
- UI npm run build: exit0, 1991 modules, fresh index-pzt6_W7N.js and unchanged index-QBSyK8ab.css.
- Root dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal: exit0, 0 warnings/errors.
- Root dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal: native2, 70 unchanged Program.cs WHITESPACE diagnostics, 0 other files.
- Root dotnet format PenguinLauncher.sln --verify-no-changes --include src/penguinlauncher-ui --verbosity minimal: exit0, no .NET edits/no-op for TS.
- Working git diff --check: exit0 after independent proven format-only normalization: pzt6_W7N HTML15 raw CR removed, five blank CSS-template lines/10 spaces removed, all non-whitespace JS identical. Actual new code/HTML asset links kept; no old bundle restore.

Controller authorized the newly exposed toast ownership defect as a separate bounded correction: retain4500ms, clear superseded timeout and owned timeout on unmount, deterministic fake-timer tests first. Full fresh matrix will follow both fixes; this phase's suite error is retained in evidence.

Preview fixtures extended only under ignored task-8-preview: first_sync => local_only/canSync true/no lastSuccessAt, then explicit success adds timestamp. Controller Chrome browser gate on pzt6_W7N: local-only had no last-success and enabled Sync; explicit click showed disabled Syncing, then Cached with displayed10/5/2026 1PM and restored Sync; narrow390 cached layout readable without observed horizontal clipping; warning/error read empty. No native effects. Screenshots remain tool-transcript observations, no persisted screenshot path invented. First-sync preview owner session9032 will stop after controller tab closure. Native Photino/vendor support remains unverified.

Separate focused first-sync commit includes only LibrarySyncStatus guard/test, fresh matching production assets, and this evidence. Toast source untouched in this commit; its correction and new matching bundle will be committed separately.


## Fix round 1b: toast resource ownership

Separate first-sync commit: 44cee002f9d2176794162cf5c8cd0099121627e4. Its full-suite exit1 is deliberately retained above, not relabeled green. Controller confirmed the unowned4500ms GameLibrary callback also existed at bda6e53 and authorized this bounded reliability correction, separate from the first-sync guard. No passive-sync Minor, backend race, provider, or session-policy changes.

Root cause: every preparing/success toast scheduled another unowned timeout. An old timeout erased its replacement and callbacks survived component unmount, eventually dispatching into the torn-down jsdom environment. GameLibrary now owns one timeout ref, clears superseded timeouts, clears it on unmount, and resets the ref when the4500ms timeout fires. Existing notification duration/layout preserved.

Strict behavioral RED, completed before production edits: UI npm test -- tests/components/GameLibrary.test.tsx --reporter=dot; exit1, 2 failed/32 passed. ReplacementToastKeepsItsOwn4500MillisecondDuration lost the success toast500ms after replacement because the old deadline fired. UnmountClearsTheOwnedToastTimeout expected0 timers but received2. Tests use real GameLibrary interactions, mock launch/preflight external boundaries, and deterministic fake timers/act, not sleeps.
GREEN, same command: exit0, 34/34. Replacement remains through the old deadline, disappears4500ms after its own creation, and unmount leaves no owned timer.

Final fresh acceptance matrix AFTER both fixes (each native exit captured immediately; root/UI directories as labeled):
- UI npm test -- --reporter=dot: exit0, 231/231 tests in13 files, no unhandled errors; duration4.96s.
- Root dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal: exit0, 681 passed/0 failed/0 skipped.
- UI npm run typecheck: exit0, both production/test TypeScript checks.
- UI npm run build: exit0, 1991 modules, NEW index-CrOjOpYu.js, unchanged index-QBSyK8ab.css, matching index.html links.
- Root dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal: exit0, 0 warnings/errors.
- Root dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal: native2, exactly70 WHITESPACE diagnostics in unchanged Program.cs, no other files; unchanged documented baseline, not a passing full formatter.
- Root dotnet format PenguinLauncher.sln --verify-no-changes --include src/penguinlauncher-ui --verbosity minimal: exit0; .NET formatter does not format TS, no-op for these files.
- Root git diff --check: initial native2 from generated HTML rawCR; final exit0 after proven format-only normalization. New JS five blank CSS-template lines/10 spaces and HTML15 rawCR normalized; all non-whitespace JS/HTML characters verified identical before/after. No old bundle restoration or semantic bundle editing. CSS unchanged. Working and staged git diff --check both exited0 immediately before the focused commit; post-commit tracked status clean and diff check0.

Changed in this separate correction: GameLibrary.tsx timer ownership, two GameLibrary.test.tsx regressions, fresh matching wwwroot JS/index with obsolete JS removed, this durable report and matching ignored local report. Self-review checked replacement deadline, unmount cleanup, unchanged4500ms duration, bounded scope, fresh asset links, and absence of backend/provider/dependency changes.

Controller first-sync browser observations on pzt6_W7N remain the actual gate evidence above, not invented observations of the subsequent CrOjOpYu bundle. Controller explicitly waived an additional timer visual gate because duration/layout are unchanged; deterministic interaction tests cover it. Owned server9032 stopped via Ctrl+C after browser completion; Get-NetTCPConnection -LocalAddress127.0.0.1 -LocalPort5188 -State Listen returned no listener. No native/vendor/data access. Final matching bundle CrOjOpYu generated after timer source change. Independent named-finding review remains controller-owned. Existing70-diagnostic formatter baseline, intentional empty providers, native Photino/vendor unverified status, Task5 deferred race and passive-sync Minor remain limitations/final triage.
