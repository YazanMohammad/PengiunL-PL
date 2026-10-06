# Library foundation: final review fixes F1-F6

Date: 2026-10-06. Worker: /root/library_final_fixes.
Worktree: C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation.
Branch: feature/library-foundation.
Fix-wave base: 6cb4ae0d0dde41389eae0650d6210e4beabc82e8.
Behavioral fix HEAD: 4b22f5e.

## Scope and result

All six named findings in the authoritative final-fix-brief.md were addressed
as bounded Task 9 regression corrections. No architecture, schema, provider,
native/session workflow, package/dependency or baseline formatter cleanup was
added. The controller's untracked whole-branch-review.md was preserved and was
never staged or committed by this worker. No merge, push or release occurred.

The final fresh matrix passed 701 backend tests and 236 UI tests across 13 UI
files. Typecheck, UI production build, and Release build exited 0; Release build
reported zero warnings/errors. Full formatter retained native exit 2 with
exactly 70 Program.cs-only whitespace diagnostics. Working and staged diff
checks exited 0. This is worker completion evidence, not the controller's final
independent review verdict or full-project completion.

## F1: app-account casing across lifecycle

Root cause: admission, binding lookup, commit account existence, disconnect
invalidation/cancellation, status, and deletion-route lookup used ordinal
profile equality while the store and projection used OrdinalIgnoreCase.

Correction: apply OrdinalIgnoreCase only to app-account identity comparisons.
Deletion resolves the stored profile and passes its canonical ID to durable
disconnect and the unchanged swapper removal. Platform restrictions and exact
product/public ID, subject, provider, binding and operation identity comparisons
remain intact.

Regression names:

- MixedCaseProfileBindingAndMembershipSyncAndStatusAgree
- MixedCaseDisconnectDurablyInvalidatesAndCancelsButRetainsDisplay
- CommitTreatsProfileCasingAsSameIdentityButRejectsDeletionOrPlatformChange
  (casing/succeeded, delete/cancelled, platform/cancelled)
- DeletionInvalidatesBeforeProfileRemoval
  (a/a existing characterization, A/A new mixed-case route/binding/membership)

RED, before production changes, root command:

```powershell
dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal --filter "FullyQualifiedName~MixedCase|FullyQualifiedName~CommitTreatsProfileCasing|FullyQualifiedName~DeletionInvalidatesBeforeProfileRemoval"
```

Native exit 1: 4 failures / 3 passes / 7 total. Expected failures: mixed-case
status was local_only instead of cached; casing-only commit cancelled instead
of succeeded; uppercase disconnect threw account_not_found; the actual HTTP
fixture could not admit sync for its mixed-case binding (409 vs 202).
Deletion/platform-change cases and the existing exact-case route passed as
characterization, not fabricated RED.

GREEN, root command:

```powershell
dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal --filter "FullyQualifiedName~LibrarySync|FullyQualifiedName~LibraryAccountDeletion|FullyQualifiedName~LibraryEndpoints"
```

Native exit 0: 85/85. The HTTP test holds profile removal, reads durable
disconnected bindings/generations 1 and 5 before releasing removal, releases a
late page, verifies cancellation and the old membership, and checks the swapper
received canonical "a". The coordinator regression reads a new store instance
to verify generation 1 is durable and cached membership remains displayable
without automatic selection. A test-only projection assertion was scoped to
public-Y because the documented store retains earlier game facts.

Commit: 8fb9032 fix(library): honor profile casing across account lifecycle.
Post-F1 full matrix: backend 687, UI 231; see matrix below.

## F2: sparse shared metadata and actions

Root cause: complete-page commit replaced an entire same-key LibraryGame,
discarding optional prior artwork, launch URI and platform metadata for every
owner, including installed URI-only entries.

Correction: one small private ReconcileGame function preserves previous optional
metadata when incoming values are null/empty/blank and accepts meaningful new
metadata. URI and its validation flag are reconciled as one unit. A validated
nonblank incoming URI replaces an old action; an incoming unvalidated URI cannot
borrow an old flag. An established validated old URI/flag is retained when the
incoming action is unvalidated. Public identity conflicts still fail before
publication; only the syncing binding's memberships are replaced.

Regression names:

- SparseCompleteSyncPreservesSharedInstalledUriAndMetadataForBothOwners
  (null and empty optional values)
- ReconcilesActionUriAndValidationAsOneUnit
  (old validated/sparse, old validated/new untrusted, new validated replacement,
   old unvalidated/new untrusted, old unvalidated/sparse)
- ReconciliationStillRejectsConflictingPublicIdentity

RED, root command:

```powershell
dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal --filter FullyQualifiedName~LibrarySyncMetadataTests
```

Native exit 1: 5 failures / 3 passes / 8 total. Both sparse cases lost old-cover;
two sparse action cases lost synthetic://old; an old validated action was
replaced by synthetic://untrusted. Existing new-action replacement, new
unvalidated action remaining untrusted, and public-conflict rejection passed
as characterization.

GREEN, root command:

```powershell
dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal --filter "FullyQualifiedName~LibrarySync|FullyQualifiedName~LaunchManagerLibrary"
```

Native exit 0: 78/78. Shared installed URI-only fixtures preserve both owners,
new title, old cover/background/platform ID, CanPlay and synthetic://old.
Each owner then launches through the actual projection/scanner/LaunchManager
pipeline with RecordingLaunchEffects; the authorized request retains the old
URI. NotInstalled fixtures assert URI/flag/CanInstall together and meaningful
new artwork/platform metadata.

Commit: 8c03e16 fix(library): reconcile sparse shared game metadata and actions.
Post-F2 full matrix: backend 695, UI 231; see matrix below.

## F3: status read crossing terminal success

Root cause: an old disk health read with ActiveOperationId was reconciled with a
terminal successful in-memory operation by substituting sync_interrupted for
its null failure code.

Correction: terminal success triggers one fresh committed health read outside
the gate. Missing operations and terminal failures retain their existing
interrupted/failure behavior. There is no retry/read-until-coherent loop.

Regression: StatusReadCrossingSuccessfulCompletionUsesCommittedHealth.
The test-only GatedLibraryStore captures an old read, blocks its return,
allows successful commit and terminal publication, then releases that old read.
It checks cached source, null failure and literal committed last-success
2026-01-01T00:00:01Z.

RED, root command:

```powershell
dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal --filter FullyQualifiedName~StatusReadCrossing
```

Native exit 1: 1 failure / 0 passes. Actual source refresh_failed vs cached.

GREEN: root full backend command in the matrix exited 0, 696/696, including
the barrier case and existing restart/missing-operation/failure tests.
The final focused backend regression command below also passed the barrier case.

Commit: 8d80a05 fix(library): reconcile health after crossed successful sync.

## F4: explicit tracking action

Root cause: passive status syncing/canSync=true/busy=false enabled the ordinary
Sync library label although clicking reuses and tracks existing work.

Correction: enabled passive syncing action says Track sync and calls the
existing explicit sync flow. Normal and first-sync accounts still say Sync
library; owned busy work says Syncing and is disabled. No mount-time polling,
new backend flow or disabled stale-status trap was added.

Regression: PassiveRunningStatusExplicitlyTracksExistingSyncAndRefreshesOnSuccess.
It renders the real hook and real LibrarySyncStatus with a complete passive
syncing fixture, checks no automatic POST/poll, enabled Track sync, one explicit
POST for alice, disabled owned Syncing, polling operation op, and one committed
refresh.

RED, UI-directory command:

```powershell
npm test -- tests/hooks/useLibrarySync.test.tsx --reporter=dot
```

Native exit 1: 1 failure / 11 passes / 12 total. Track sync was absent; the
enabled button was Sync library.

GREEN, UI-directory command:

```powershell
npm test -- tests/hooks/useLibrarySync.test.tsx tests/components/LibrarySyncStatus.test.tsx --reporter=dot
```

Native exit 0: 24/24 across 2 files. Full UI: 232/232 across 13 files;
typecheck and build exit 0.

Existing real HTTP operation-reuse proof was freshly rerun (no duplicate test
needed), root command:

```powershell
dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal --filter FullyQualifiedName~SyncIs202WithReusableOperationId
```

Native exit 0: 1/1. Both POSTs return 202 and the same operation ID while the
provider is held; provider calls remain exactly one.

Historical Task 8 preview qualification: its blanket disabled-sync-controls
claim applies to unavailable/disconnected or hook-owned busy fixtures, not
every passive syncing/canSync=true/busy=false state. That passive state keeps a
usable explicit tracking escape. This report qualifies the claim without
editing or falsifying historical preview evidence.

Commit: dcbc8f8 fix(ui): label explicit tracking of existing library sync.
Matching generated JS: index-sv3ZeRW2.js (subsequently replaced by F5 build);
CSS remains index-QBSyK8ab.css.

## F5: launch continuation lifetime

Root cause: unmount cleanup cleared the existing toast timer, but an unresolved
direct/conflict launch continuation could later create a new timer, toast,
refresh or launching-state update.

Correction: component lifetime guards showToast, preflight-conflict UI updates,
launch-success UI continuations, account refresh and finally-state updates.
The already-authorized backend request continues; launch ordering and arguments
are preserved. The mounted effect reestablishes ownership under StrictMode.

Regression cases (all under React.StrictMode):

- UnmountedPendingdirectLaunchresolveHasNoToastTimerOrAccountRefresh
- UnmountedPendingdirectLaunchrejectHasNoToastTimerOrAccountRefresh
- UnmountedPendingconflictLaunchresolveHasNoToastTimerOrAccountRefresh
- UnmountedPendingconflictLaunchrejectHasNoToastTimerOrAccountRefresh

Each holds the actual API boundary promise, verifies exactly one launch request
with alpha/undefined for direct and alpha/bob for conflict, unmounts, drains
the real dialog's unrelated focus-restoration timers, resolves/rejects, and
asserts zero new remaining timers and zero account refresh.

Completed behavioral RED before production fix, UI command:

```powershell
npm test -- tests/components/GameLibrary.test.tsx -t UnmountedPending --reporter=dot
```

Native exit 1: 4 failures / 34 skipped. All four continuations created one
post-unmount timer (4500 ms), expected zero.

Test setup iterations are not hidden as product RED: the first full component
attempt exited 1 with 17 failures/21 passes. Direct resolve/reject reproduced
the late timer; conflict cases initially queried the dialog within the same
act before React committed it. A setTimeout spy restored the fake timer
function after global timer cleanup, causing 13 unrelated timeout failures.
A focused setup iteration had 4 failures/34 skipped (2 direct behavioral
failures and 2 conflict setup failures). Splitting act allowed the completed
four-case behavioral RED above. An intermediate post-fix full run exited 1
with 15 failures/23 passes: 2 conflict cases counted Radix's existing focus
timers, plus the same 13 timer-cleanup-induced timeouts. A focused post-fix
run had 2 passes/2 failures/34 skipped for those Radix timer counts.
The final tests remove the timer spy and drain only already pending dialog
timers before observing the separate launch continuation. Production fixes
were not expanded to accommodate test-fixture errors.

The 13 setup-induced timeout cases were:
DisconnectedCachedOwnerIsExplicitNotAutomaticCandidate; targets the selected
standby account and skips automatic preflight; asks for a profile before
launching a multi-owner title; honors a server preflight conflict before a
launch; grid/list x body/Details x Escape/Close (all eight restores initiating
focus cases); announces a failed launch without opening details.

GREEN, UI command:

```powershell
npm test -- tests/components/GameLibrary.test.tsx --reporter=dot
```

Native exit 0: 38/38. Includes existing 4500 ms replacement-duration,
unmount cleanup, launch argument/order and dialog tests. Full UI: 236/236
across 13 files; typecheck and build exited 0. No unresolved test failure remains.

Commit: e8728dd fix(ui): guard late launch effects after library unmount.
Matching generated JS: index-B6kHDY5V.js.

## F6: null platform metadata validation

Root cause: store game validation checked Name but omitted PlatformGameId;
explicit persisted null was accepted and forwarded to consumers that require
the string default.

Correction: reject explicit null PlatformGameId at the store validation
boundary. Missing metadata still receives the existing empty-string default;
empty remains valid. No schema conversion or malformed-document repair was added.

Regression names:

- InvalidBindingsAreRejected (added explicit-null PlatformGameId member-data case)
- InvalidPersistedRecordsFailClosed (same explicit-null case, no backup)
- NullPlatformMetadataInPrimaryRecoversValidBackupWithoutChangingFiles
- AbsentOrEmptyPlatformMetadataRemainsCompatibleThroughUpdate (absent and empty)

RED, root command:

```powershell
dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal --filter FullyQualifiedName~LibrarySnapshotStoreTests
```

Native exit 1: 3 failures / 92 passes / 95 total. Update and persisted null
threw no exception; invalid primary did not select the valid backup
(expected recovered_backup, actual null). Absent/empty cases passed immediately
as compatibility characterization.

GREEN: identical command, native exit 0: 95/95. Recovery verifies revision 7,
valid-platform and byte-identical original primary/backup files; Update
rejection preserves primary bytes. Absent/empty survive read, transactional
write and fresh-store read.

Commit: 4b22f5e fix(library): reject explicit null platform game metadata.

## Full verification matrix and native exits

All commands below use the isolated worktree root unless marked UI directory
(src/penguinlauncher-ui). Each native invocation immediately saved
$LASTEXITCODE to a task-local variable and printed it before another native
command. Independent checks were run concurrently; dependent builds, edits and
commits were ordered. No formatter/advisory remediation was performed.

| Command | After F1 | After F2 | Final after F6 |
| --- | --- | --- | --- |
| dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | exit 0, 687/687 | exit 0, 695/695 | exit 0, 701/701 |
| UI: npm test -- --reporter=dot | exit 0, 231/231, 13 files | exit 0, 231/231, 13 files | exit 0, 236/236, 13 files |
| UI: npm run typecheck | exit 0 | exit 0 | exit 0 |
| UI: npm run build | exit 0 | exit 0 | exit 0 |
| dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | exit 0, 0 warnings/errors | exit 0, 0 warnings/errors | exit 0, 0 warnings/errors |
| dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | exit 2, 70 Program.cs diagnostics | exit 2, same 70 Program.cs diagnostics | exit 2, same 70 Program.cs diagnostics |
| git diff --check | exit 0 after proven generated whitespace normalization | exit 0 after normalization | exit 0 after normalization |
| git diff --cached --check | exit 0 | exit 0 | exit 0 |

Final formatter output exactly matched post-F1 output including all 70
diagnostic lines; Program.cs is unchanged from fix-wave base. No new diagnostic
outside that existing file was reported. Ordinary Git LF-to-CRLF notices are
recorded as Git normalization notices, not suppressed test/build warnings.

Additional final focused regression rerun, root:

```powershell
dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal --filter "FullyQualifiedName~MixedCase|FullyQualifiedName~CommitTreatsProfileCasing|FullyQualifiedName~DeletionInvalidatesBeforeProfileRemoval|FullyQualifiedName~LibrarySyncMetadataTests|FullyQualifiedName~StatusReadCrossing"
```

Native exit 0: 16/16 (F1 7, F2 8, F3 1).
No failures or skips in the final full backend/UI suites.

## Generated bundle provenance and whitespace proof

Every UI behavior commit contains freshly generated matching HTML/assets.
F4 built sv3ZeRW2 JS; F5 and the final rebuild generated B6kHDY5V JS.
Final index.html references /assets/index-B6kHDY5V.js and
/assets/index-QBSyK8ab.css. Final Vite build reported 1991 modules, HTML 0.73 kB,
CSS 26.01 kB, JS 355.69 kB, and native exit 0.

Only observed generated CR characters and whitespace-only blank lines were
normalized. The normalization was a mechanical formatting command: remove CR,
then replace multiline ^[ \t]+$ with empty. JS affected five blank lines inside
generated CSS templates between complete rules (B6kHDY5V lines 277/281/285/289/293,
two spaces each, ten total); HTML affected generated line endings. This corrects
the prior license-comment description per the independent scoped re-review on
2026-10-06. CSS was not rewritten or
collapsed, preserving rule boundaries. No old HEAD bundle was restored.

After F1/F2, rebuilt normalized HTML and CrOjOpYu JS compared equal to current
HEAD. For F4/F5 new output, non-whitespace content compared equal before/after
normalization. After the final fresh build, normalized HTML, B6kHDY5V JS and
QBSyK8ab CSS each compared equal to HEAD; all three separately reported
NONWHITESPACE_UNCHANGED=True. Whitespace normalization left no generated drift.

## Self-review and limitations

Reviewed the complete source/test diff from 6cb4ae0 through the behavioral
fixes, all production hunks, focused test paths and the final staged diff.
Checked F1 profile comparers against store/projection conventions and preserved
exact non-profile identities/platform restrictions. Checked F2 action-unit
branches against literal URI/flag expectations, both owners, identity conflict,
and actual synthetic launch consumer. Checked F3 for I/O outside gate and
bounded fresh read, F4 for explicit-only hook flow, F5 for both continuation
paths/StrictMode/duration, and F6 for rejection versus compatibility/recovery.
No additional production change was needed during self-review.

Mutation checks: returning to ordinal profile comparisons breaks lifecycle and
HTTP cases; overwriting sparse records breaks metadata/CanPlay/URI assertions;
OR-ing validation flags would fail the URI/flag pair assertions; marking
successful crossed health interrupted breaks the barrier test; reverting the
label breaks the exact real component/hook fixture; removing either success
continuation lifetime guard or showToast guard breaks late launch timer/refresh
cases; removing the null check breaks Update/read/backup recovery cases.
No test-only lifecycle helpers were added to production code.

All filesystem work used temporary injected roots. Providers/games/accounts
were synthetic. Native operations terminate at injected effects; no real
AppData, credential/sign-in, vendor process, account session, game launch or
live-provider operation occurred. Production providers intentionally remain
empty. No configured ESLint or native E2E runner exists. Photino, vendor
authentication, real library completeness/license availability, native
session restoration/game startup, power-loss recovery and actual drive/ACL
faults remain unverified. Existing nine npm advisories and Program formatter
baseline are outside this wave. A cancellation-ignoring provider can retain
capacity and delay disposal as documented by the original foundation.

The controller's scoped independent review and final documentation handoff
remain required after this worker report.
