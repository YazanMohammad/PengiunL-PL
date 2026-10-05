# Task 7: launch membership selection and effects boundary

Status: implemented; ready for controller-owned independent review.
Worktree: C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation
Branch: feature/library-foundation
Parent/base: 60ab8c72f86a382cb76c3d170a7fdc59da32d2f6
Date: 2026-10-05

## Scope and implementation

This is the bounded adaptation of existing launch targeting/effects inside the approved architectural design. The task brief, shared task-context, approved spec (including launch compatibility), and implementer template supplied the scope; no fresh design gate, whole implementation plan, helper/subagent, provider, UI feature, or integration expansion was used.

- Added pure LibraryLaunchPolicy.Resolve and LibraryLaunchDecision with the requested signatures.
- Automatic targets/conflicts use authenticated/validated-cache membership, CanAutoSelect, and an existing same-platform stored profile. AssociatedAccountIds are never authority.
- An explicit requested account takes precedence over a stored preference. Missing/cross-platform targets fail; a verified entry requires eligible membership for requested or mapped targets. Unverified installed games retain same-platform preferences or current-session launch.
- Disconnected membership is retained by projection; it cannot auto-select a target. Explicit same-platform selection with eligible disconnected membership remains possible, as the restriction is on silent automatic swapping.
- Launch and conflict lookup use GameScannerService.GetGamesAsync projection; legacy storage is read only for GameAccountMappings. Account reads use IStoredAccountCatalog, never account discovery/session capture.
- Installed requires CanPlay; NotInstalled requires CanInstall; Unknown permits neither. Rejection occurs before any active lookup, swap, delay, or launch effect.
- Added ILaunchEffects and production LaunchEffects together in ILaunchEffects.cs. Active lookup, swap, the existing 2500ms delay, Riot client arguments/path selection, URI preference/exclusion, executable fallback and ordering were moved mechanically. Real AccountSwapperService/platform swappers and ProcessHelper were not changed.
- Successful native process request is described as "Launch requested", not verified game startup. LaunchGameAsync/CheckForConflictAsync and LaunchResult/ConflictInfo shapes remain unchanged.
- Extended the existing AddLibraryServices registration with the policy and production effects adapter, using TryAddSingleton.
- Adapted only the required GuardApiFixture constructor wiring; its null scanner/storage/catalog remain documented guard-only no-I/O sentinels. Successful launch tests instead use a real projector/scanner over a synthetic in-memory library document, synthetic passive catalog, temporary legacy preference storage, and recording effects.

## TDD and characterization evidence

All root commands below ran from the worktree above. Native exit code was captured immediately after every verification command:

```powershell
<command>; $task7Exit = $LASTEXITCODE; Write-Output "TASK7_EXIT=$task7Exit"; exit $task7Exit
```

### Safety prerequisite: existing effects characterization

Tests were written first with RecordingLaunchEffects, then the seam was mechanically extracted while preserving the legacy targeting policy.

Exact command:

```powershell
dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~ExistingEffectsOrderIsPreserved --verbosity minimal
```

Setup compilation attempts are separate from behavioral RED: first exit 1 reported CS0103 at ILaunchEffects.cs lines 48/59 because two moved logger references still used _logger; the second exit 1 reported missing Fact/FactAttribute because the new test lacked the repository's explicit using Xunit import. Systematic-debugging traced each to the newly moved/created source and working repository patterns; the minimal reference/import corrections resolved them.

Final characterization: exit 0, Failed 0, Passed 1, Skipped 0, Total 1. ExistingEffectsOrderIsPreserved asserted active:Epic, swap:Epic:a, delay, launch:game in order, successful request and swapped flag. Only the recording adapter was invoked; the initial account listing double was synthetic and all its session methods threw. This passing characterization is not ownership RED. The final version uses the synthetic projected-game/passive-catalog fixture after integration.

### Behavioral RED 1: existing launch regressions

Exact command:

```powershell
dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LaunchManagerLibraryTests --verbosity minimal
```

Exit 1; Failed 5, Passed 1, Skipped 0, Total 6. Relevant output:

```text
VerifiedEntryRejectsNonMemberPreference: Assert.False; Expected False, Actual True
LaunchReadsProjectionNotLegacyGames: Expected "Synthetic title", Actual "Stale legacy title"
CrossPlatformExplicitTargetNeverSwaps: Assert.False; Expected False, Actual True
MappedAccountIsNotAnOwner: Assert.Null; Actual ConflictInfo with inferred associated candidates
DisconnectedSingleOwnerDoesNotAutoSwap: Assert.False(AccountSwapped); Expected False, Actual True
ExistingEffectsOrderIsPreserved: passed
```

These fail for the intended existing bugs: legacy games override projected data; associations invent candidates; preferences bypass membership/platform eligibility; disconnected membership silently selects a swap. The mapped preference portion already worked and was not claimed as failing behavior; the same test's independent unmapped inferred-association preflight exposed the fabricated conflict. All active/swap/process/delay calls terminate in the recording boundary.

### Pure-policy RED

Tests were written before policy behavior; a compiling empty decision stub isolated behavior from missing-symbol/compiler errors.

Exact command:

```powershell
dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibraryLaunchPolicyTests --verbosity minimal
```

Exit 1; Failed 9, Passed 2, Skipped 0, Total 11. UnverifiedInstalledPreferenceRemainsExplicit (2 rows), RequestedTargetOverridesPreference, DisconnectedMembershipAllowsExplicitPreference, ConnectedSingleMemberIsSelected expected a/b but received null. InvalidExplicitTargetFails (2 rows) and VerifiedEntryRequiresMembershipForPreferences expected failure codes but received null. OnlyEligibleExistingSamePlatformMembersAreCandidates expected exactly a,b but received an empty array. Empty associated-only and disconnected-auto cases already matched the empty stub and were not fabricated RED.

Implemented membership resolution and projected/passive integration; combined focused command below then passed 17/17, exit 0.

### Behavioral RED 2: action guards and additional launch cases

Exact command (same manager filter):

```powershell
dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LaunchManagerLibraryTests --verbosity minimal
```

Exit 1; Failed 3, Passed 15, Skipped 0, Total 18. UnknownInstallCannotInferInstall, UninstalledWithoutValidatedActionIsUnavailable, InstalledWithoutLaunchMetadataIsUnavailable each failed Assert.False (Expected False, Actual True). The pre-guard manager sent a launch effect despite the projected unavailable action. Implemented status/action guards after observing these failures.

Additional already-correct characterization cases: TwoConnectedOwnersPrompt (precisely a,b, no extra profile and zero effects), DeletedAccountCannotBeTargeted, InstalledCurrentSessionStillLaunches, ExistingKnownTargetSwapThenLaunchOrder, MatchingActiveAccountSkipsSwapAndDelay, FailedSwapDoesNotLaunch, ValidatedInstallActionRetainsProtocolLaunchRequest, MissingLegacyGameStillUsesProjection, RejectedLaunchRequestReportsFailure.

### Focused GREEN

Exact command:

```powershell
dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~LibraryLaunchPolicyTests|FullyQualifiedName~LaunchManagerLibraryTests" --verbosity minimal
```

Exit 0; Failed 0, Passed 29, Skipped 0, Total 29. No test/build warnings.

LaunchManagerLibraryTests: ExistingEffectsOrderIsPreserved, MappedAccountIsNotAnOwner, CrossPlatformExplicitTargetNeverSwaps, DisconnectedSingleOwnerDoesNotAutoSwap, VerifiedEntryRejectsNonMemberPreference, LaunchReadsProjectionNotLegacyGames, TwoConnectedOwnersPrompt, DeletedAccountCannotBeTargeted, UnknownInstallCannotInferInstall, UninstalledWithoutValidatedActionIsUnavailable, InstalledWithoutLaunchMetadataIsUnavailable, InstalledCurrentSessionStillLaunches, ExistingKnownTargetSwapThenLaunchOrder, MatchingActiveAccountSkipsSwapAndDelay, FailedSwapDoesNotLaunch, ValidatedInstallActionRetainsProtocolLaunchRequest, MissingLegacyGameStillUsesProjection, RejectedLaunchRequestReportsFailure.

LibraryLaunchPolicyTests: AssociatedIdsDoNotInventCandidates, UnverifiedInstalledPreferenceRemainsExplicit (2), RequestedTargetOverridesPreference, InvalidExplicitTargetFails (2), VerifiedEntryRequiresMembershipForPreferences, ConnectedSingleMemberIsSelected, DisconnectedSingleOwnerDoesNotAutoSwap, DisconnectedMembershipAllowsExplicitPreference, OnlyEligibleExistingSamePlatformMembersAreCandidates.

## Full verification matrix after the final behavior change

Root unless UI working directory explicitly stated: src/penguinlauncher-ui.
Each command captured the native exit immediately into $task7Exit, printed its task-specific label, and explicitly exited with it.

| Command | Exit | Fresh result |
| --- | --- | --- |
| dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | 0 | Failed 0, Passed 681, Skipped 0, Total 681 |
| UI: npm test -- --reporter=dot | 0 | 9 files, 169/169 tests |
| UI: npm run typecheck | 0 | tsc --noEmit and test tsconfig passed |
| UI: npm run build | 0 | 1988 modules; unchanged bundle identities index-B_76knR7.js / index-npkNKYyz.css |
| dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | 0 | 0 warnings, 0 errors; repeated sequentially after backend test/UI build, same result |
| dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | 2 | 70 WHITESPACE diagnostics, all unchanged Program.cs; no other files/codes |
| git diff --check | 0 | Final working diff clean after proven generated whitespace restoration |

Backend test count grows from Task 6's 652 to 681 by the 29 Task 7 cases. No unrelated failing tests occurred. No configured ESLint/browser E2E command was invented. Existing nine npm advisories were not remediated; this task added no dependencies.

### Formatter trace and scoped verification

The established pre-task formatter baseline is 165 WHITESPACE diagnostics: Program.cs 70 and LaunchManagerService.cs 95 (Task 6 durable report). This task does not modify Program.cs. The old LaunchManagerService launch workflow was under-indented; replacing that workflow with membership orchestration and moving the process helpers removes the 95 LaunchManager diagnostics. No whole-file formatter mutation or unrelated baseline cleanup was used.

Fresh full formatter diagnostics range from Program.cs(49,9) through Program.cs(156,9), all WHITESPACE, count 70 (counted from full captured native output). LaunchManager/effects/policy/tests introduce zero remaining diagnostics.

Scoped command:

```powershell
dotnet format PenguinLauncher.sln --verify-no-changes --include src/PenguinLauncher/Services/Library/LibraryLaunchPolicy.cs src/PenguinLauncher/Services/LaunchManager/ILaunchEffects.cs src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs src/PenguinLauncher/Services/Library/LibraryServiceRegistration.cs tests/PenguinLauncher.Tests/Fixtures/RecordingLaunchEffects.cs tests/PenguinLauncher.Tests/Fixtures/GuardApiFixture.cs tests/PenguinLauncher.Tests/Library/LaunchManagerLibraryTests.cs tests/PenguinLauncher.Tests/Library/LibraryLaunchPolicyTests.cs --verbosity minimal
```

Initial scoped exit 2: three WHITESPACE diagnostics on the new policy test's multiline object initializer (line 90/91). Corrected only those task-authored initializer lines with apply_patch. Final scoped exit 0, no output except TASK7_scoped-format_EXIT=0.

### Generated build whitespace and diff checks

UI build generated only known CR/extra-CR HTML drift and five whitespace-only blank lines embedded in the toast CSS template in the existing JS bundle. Before restoration, for index.html and index-B_76knR7.js separately, read HEAD with git show and working bytes with ReadAllText; remove carriage returns and spaces/tabs on blank lines. Both printed NORMALIZED_HEAD_EQUIVALENT=True. Inspected git diff --unified=0 for JS: only lines 277/281/285/289/293 gained two spaces.

Restored only those five blanks and the proven equivalent HTML lines using apply_patch. The first HTML patch touched just its first line and left remaining CR drift; the complete inspected HTML hunk then restored all proven line-ending-only changes. Initial/post-partial diff checks exited 2 solely for generated whitespace; final git diff --numstat -- src/PenguinLauncher/wwwroot had no output and git diff --check exited 0. No wwwroot artifact is included in this Task 7 commit; Task 8/9 own UI bundle changes.

## Changed files

- src/PenguinLauncher/Services/Library/LibraryLaunchPolicy.cs (new pure policy/decision)
- src/PenguinLauncher/Services/LaunchManager/ILaunchEffects.cs (new boundary/mechanical production adapter)
- src/PenguinLauncher/Services/LaunchManager/LaunchManagerService.cs (projection/catalog targeting and action guards)
- src/PenguinLauncher/Services/Library/LibraryServiceRegistration.cs (two singleton registrations)
- tests/PenguinLauncher.Tests/Library/LibraryLaunchPolicyTests.cs (11 cases)
- tests/PenguinLauncher.Tests/Library/LaunchManagerLibraryTests.cs (18 cases/synthetic fixtures)
- tests/PenguinLauncher.Tests/Fixtures/RecordingLaunchEffects.cs (recording/no-I/O native boundary)
- tests/PenguinLauncher.Tests/Fixtures/GuardApiFixture.cs (only constructor/sentinel adaptation)
- docs/superpowers/reports/library-foundation/task-7.md (durable evidence)
- .superpowers/sdd/2026-10-05-library-foundation/task-7-report.md (matching controller-local evidence; ignored by Git)

## Self-review, limits, concerns

Read the complete source/test diff and new files. Checked unchanged public method/response contracts, membership vs preference separation, same-platform resolution, explicit/disconnected semantics, no effects on failure/conflict, exactly one process request, swap failure short-circuit, matching-active no delay, scanner projection lookup, passive profile use, and production DI registration within the existing subsystem. Mechanical adapter retains the previous Riot/URI/executable logic and logger messages. No unrelated Program/scanner/swapper/UI changes or baseline formatting cleanup.

All successful-launch tests use synthetic projections and recording effects. No real AppData/vendor files, credentials, native session inspection/capture/swap, process termination, game/app launch, or real 2500ms delay were used. Synthetic temporary state directories are disposed by fixtures.

The tests prove targeting/orchestration and action rejection; they do not certify live vendor session restoration, license availability, actual game startup, or native runtime behavior. Production effect behavior is preserved by mechanical extraction and self-review, not exercised against a user's sessions. Independent spec/quality review remains controller-owned after this focused commit. Full formatter remains nonzero only for the untouched Program baseline. No correctness/scope doubts remain from self-review.

Commit subject: fix: select launch accounts from library membership evidence
No merge, push, or release.

## Final Git verification

Final working git diff --check: exit 0.
Initial staged check: exit 2 solely for this report's extra blank line at EOF; removed that task-authored blank line with apply_patch.
Final staged git diff --cached --check: exit 0.
