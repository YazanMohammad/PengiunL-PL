# Task 4: local discovery and scanner delegation

Base: 5d38e83a3f2c5aece3629e429fa5b449757b468f.
Worktree: C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation.
Branch: feature/library-foundation.
Scope: Task 4 only; independent review is owned by the controller.

## Implemented

- Added complete/partial/unavailable/error LocalScanOutcome and optional IOutcomeGameScanner alongside unchanged IGameScanner methods. Existing production scanners remain unchanged; legacy adaptation always reports partial, never successful completeness.
- Added cancellable installation checks: existing absolute paths provide positive evidence; missing paths become NotInstalled only after a ready root and accessible ancestor establish absence. Unavailable, inaccessible, invalid, and relative paths return Unknown.
- Discovery runs migration first, fails safely on corrupt stored accounts, and transactionally updates installation observations, metadata, and inferred hints. Complete absence applies only to matching platform/covered location; membership snapshots, bindings, and health remain intact.
- GameScannerService retains both public method signatures and delegates to discovery/store/migration/projection/catalog. Passive reads never scan or request metadata/account discovery. No projected games or other state are written to legacy storage.
- Extracted exactly the existing migration key policy into controller-approved LibraryLegacyIdentity, used by migration and discovery without changing its behavior. Original PlatformGameId remains independent of key; blank non-null titles remain legal. Established stable public IDs and validated launch actions survive local metadata updates.
- Added AddLibraryServices with TimeProvider.System, fixed AppData/PenguinLauncher/state.json and AppData/PenguinLauncher/library roots, and registered store/filesystem/catalog/projection/migration/probe/discovery. Program calls it in the same change as scanner dependencies.
- Adapted GuardApiFixture's old constructor call to its documented guard-only null-dependency scanner sentinel. Invalid-body requests must reject before lookup/I/O; successful library tests use actual temporary-root stores. Controller confirmed this necessary constructor compatibility change.

## TDD evidence

Commands ran at the worktree root unless noted. Fixtures use synthetic accounts/games, TemporaryDirectory, real JsonStorageService/LibrarySnapshotStore, fake scanners, and a recording/rejecting IAccountSwapper. No personal AppData, real vendor swappers, sessions, or processes were used.

### Old-service behavioral RED before replacing implementation/constructor

Command:
    dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~GameScannerServiceTests --verbosity minimal

Exit 1; failed 3, passed 0, total 3. Exact relevant failures:
- ScanDoesNotAssignAllPlatformAccounts: Assert.Empty() Failure: Collection was not empty; Collection: ["a", "b"].
- ScanMappingDoesNotProveOwnership: Assert.Empty() Failure: Collection was not empty; Collection: ["a"].
- ScanDoesNotCallAccountSwapperDiscovery: Assert.Equal() Failure: Values differ; Expected: 0; Actual: 1.

The OLD service received safe injected temp-root JsonStorageService, synthetic A/B profiles, fake Epic scanner, and actual AccountSwapperService composed solely from the fake swapper. These failures pin blanket ownership, mapping-as-ownership, and scan-time account discovery.

Additional OLD passive-read RED:
    dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~EmptyPassiveReadDoesNotScan|FullyQualifiedName~PhysicalProbeDistinguishesExistingAndKnownMissingPaths" --verbosity minimal

Exit 1; failed 2, passed 0. EmptyPassiveReadDoesNotScan expected empty and instead received the fake epic-a game because empty GET triggered a scan. PhysicalProbeDistinguishesExistingAndKnownMissingPaths separately reached its compiling probe skeleton and received NotImplementedException.

### Contract compilation versus scan behavior

Minimal compiling outcome/probe/discovery skeletons were added before behavior; no contract compilation error is claimed as behavioral RED.

Command:
    dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LocalLibraryDiscoveryTests --verbosity minimal

Exit 1; failed 9, passed 0. Tests reached the skeleton, which threw NotImplementedException; cancellation expected OperationCanceledException but received NotImplementedException. Unread primary-constructor parameter warnings existed only in the temporary skeleton.

A passive projection-only skeleton then exercised the real persisted fixtures:
    dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~LocalLibraryDiscoveryTests|FullyQualifiedName~ScannerDependenciesResolveWithoutVendorCalls" --verbosity minimal

Exit 1; failed 6, passed 4, total 10. Five actual discovery behavior failures:
- UnavailableDriveBecomesUnknown: Assert.False() Failure; Expected: False; Actual: True.
- AccessDeniedIsNotAbsence: Assert.Equal() Failure; Expected: Unknown; Actual: Installed.
- SuccessfulAbsenceRemovesInstallNotMembership: Expected: NotInstalled; Actual: Installed.
- CompleteCoveredRootOnlyChangesThatRoot: Expected: NotInstalled; Actual: Installed.
- LocalHintsAreInferredAndLegacyBytesStayUntouched: Sequence contains no elements, because the discovered Steam entry was not yet published.

The four passing cases (partial retention, skipped account-library retention, failed-scan membership retention, pre-cancellation) are passing characterization of existing projection/store behavior, not fabricated RED.

The sixth failure was an incomplete DI test fixture: missing JsonStorageService while resolving the OLD scanner constructor. Excluded from meaningful RED. Added safe temp-root storage matching Program's existing registration, then reran:
    dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~ScannerDependenciesResolveWithoutVendorCalls --verbosity minimal

Exit 1, failed 1: No service for type 'PenguinLauncher.Services.Library.LocalLibraryDiscovery' has been registered.
This pins missing foundation registration with complete safe construction dependencies. Final test also performs an empty passive read through real registrations plus synthetic root overrides; scanner and swapper counters remain zero.

### GREEN and honest characterization

    dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~LocalLibraryDiscoveryTests|FullyQualifiedName~GameScannerServiceTests|FullyQualifiedName~LibraryMigrationTests" --verbosity minimal

First GREEN exit0: 41/41. Added passing characterization for unsuccessful payloads, corrupt-account failure before mutation, stable Steam identity/validated action preservation, and scan-only/passive-read forbidden-account counters; GREEN47/47. Added service-level cached-online-membership retention characterization; final GREEN48/48. No warnings/errors in GREEN. Migration tests remain green with shared identical identity rules.

Final exact focused Task4 command:
    dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~LocalLibraryDiscoveryTests|FullyQualifiedName~GameScannerServiceTests" --verbosity minimal

Exit0: Passed! - Failed: 0, Passed: 22, Skipped: 0, Total: 22.

Cases first written after already-correct code passed are characterized honestly; no retroactive RED claim.

## Unexpected failures and systematic debugging

- New constructor initially produced CS7036 at GuardApiFixture.cs:56 (missing catalog argument). Read exact fixture and searched all direct GameScannerService constructions before fixing its documented no-I/O invalid-body sentinel. This is a compilation compatibility failure, not behavioral RED. All guard tests pass in full suite.
- Initial formatter native2 showed166 WHITESPACE, Program71 versus baseline70. Traced the new diagnostic to the inserted Program registration line indentation. Corrected only that authored line. Final native2/tool2 returns165 exactly: Program70, untouched LaunchManager95, other error kinds0.
- apply_patch rejected a call containing delete/add operations on the same scanner path; no files changed in that call. Split into sequential apply_patch operations. A report-generation JS template with unescaped Markdown backticks also failed before writing; corrected the orchestration input. No shell write shortcuts were used.
- UI build reproduced known generated CR/blank CSS-template-string whitespace drift. Compared each generated HTML/JS file to HEAD after removing CR and whitespace-only line content solely for comparison: normalizedEqual=True. Restored only proven drift with apply_patch. No substantive artifacts discarded or committed.
- Final staged diff check found one new blank line at report EOF (exit2), missed by unstaged diff because the report was then untracked. An orchestration call still created the initial commit; removed only the report's extra final blank line, verified the complete staged diff, and amended that focused commit. No production/test code changed in this correction.

## Final full matrix

Repeated all checks after the final authored Program indentation correction. No production code changed after these final checks.

| Directory | Command | Exit/result |
| --- | --- | --- |
| Worktree root | dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | 0; 567 passed, 0 failed/skipped |
| src/penguinlauncher-ui | npm test -- --reporter=dot | 0; 169 passed across9 files |
| src/penguinlauncher-ui | npm run typecheck | 0; application/test projects pass |
| src/penguinlauncher-ui | npm run build | 0; 1,988 modules; existing index-B_76knR7.js/index-npkNKYyz.css |
| Worktree root | dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | 0; 0 warnings/errors |
| Worktree root | dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | native/tool2; baseline165 WHITESPACE, Program70/LaunchManager95, other kinds0 |
| Worktree root | git diff --check | 0 after proven generated drift restoration |

Formatter wrapper captured $taskFormatExit = $LASTEXITCODE immediately after native invocation, before output conversions/logging, then explicitly exit $taskFormatExit. Counts use regex allowing PowerShell wrapping. Program's full diagnostics are reported even though Program is touched; newly inserted line contributes no new failure.

Final additional scoped formatter:
    dotnet format PenguinLauncher.sln --verify-no-changes --include src/PenguinLauncher/Services/GameScanner/GameScannerService.cs src/PenguinLauncher/Services/GameScanner/IGameScanner.cs src/PenguinLauncher/Services/Library/LocalLibraryDiscovery.cs src/PenguinLauncher/Services/Library/InstallationProbe.cs src/PenguinLauncher/Services/Library/LibraryServiceRegistration.cs src/PenguinLauncher/Services/Library/LibraryLegacyIdentity.cs src/PenguinLauncher/Services/Library/LibraryMigration.cs tests/PenguinLauncher.Tests/Library/LocalLibraryDiscoveryTests.cs tests/PenguinLauncher.Tests/Library/GameScannerServiceTests.cs tests/PenguinLauncher.Tests/Fixtures/GuardApiFixture.cs --verbosity minimal

Exit0 with no output; immediate native exit capture and explicit exit. Program omitted only from this ADDITIONAL check; full Program baseline evidence remains above. Git's LF-to-CRLF conversion warnings are distinct from whitespace check failures. No unrelated baseline formatting/dependency remediation.

## Files and self-review

Created:
- src/PenguinLauncher/Services/Library/LocalLibraryDiscovery.cs
- src/PenguinLauncher/Services/Library/InstallationProbe.cs
- src/PenguinLauncher/Services/Library/LibraryServiceRegistration.cs
- src/PenguinLauncher/Services/Library/LibraryLegacyIdentity.cs (controller-approved sole additive file-map refinement)
- tests/PenguinLauncher.Tests/Library/LocalLibraryDiscoveryTests.cs
- tests/PenguinLauncher.Tests/Library/GameScannerServiceTests.cs

Modified:
- src/PenguinLauncher/Services/GameScanner/GameScannerService.cs
- src/PenguinLauncher/Services/GameScanner/IGameScanner.cs
- src/PenguinLauncher/Services/Library/LibraryMigration.cs
- src/PenguinLauncher/Program.cs
- tests/PenguinLauncher.Tests/Fixtures/GuardApiFixture.cs

Reports:
- .superpowers/sdd/2026-10-05-library-foundation/task-4-report.md
- docs/superpowers/reports/library-foundation/task-4.md

Self-review read actual service/interface/Program/migration/fixture diffs and new files. Discovery never replaces verified memberships, bindings, or health. Public ID, original PlatformGameId, blank titles, and validated action retention have coverage. Invalid/error/unavailable payloads cannot claim metadata or completeness. Absence is scoped to matching locations/platforms. Source inspection found no account swapper, provider, sync, or legacy-write dependency in service/discovery; legacy byte equality tests pin no mutation. Temporary fixtures own disposal/cleanup. No production scanner or protocol internals changed.

## Limits and concerns

No unresolved Task4 correctness concern from self-review. Independent review remains controller-owned.

ILibraryProvider/coordinator do not exist yet (Task5). No invented contract or provider call-counter test is claimed. Task4 verifies zero current account discovery/capture/swap calls and structurally no provider/sync dependency. Controller explicitly assigns fake-provider zero-call assertions for read/scan to Task6 after coordinator exists.

Unavailable/access-denied discovery tests use injected IInstallationProbe returning Unknown. Physical probe tests use only safe existing/missing temporary paths and invalid relative paths. No personal drive/ACL/vendor manipulation occurred. These prove local contract behavior, not live vendor/connector support. Actual HTTP/provider/UI/launch integration belongs to later designated tasks. Baseline165 formatter diagnostics and previously reported dependency advisories remain unchanged.

## Fix round 1: preserve established public identity during product metadata enrichment

Base: 01169f6d405cc2e72a6d5c3e5e3d24c84a1a4763.
Independent review found that migration's valid Steam publicId steam_123 with missing PlatformGameId becomes key legacy:steam_123, while later scanner metadata123 derives key123. Key-only discovery inserts duplicate publicId and fails the entire valid library transaction. Reverse loss of metadata also splits the established card. An occupied new product key could instead overwrite another card.

Systematic debugging read the selection/merge path, shared legacy identity policy, store transaction/duplicate-public validation, and the actual fixture. Confirmed no scanner/provider rewrite is required. Controller ruling permits exact same-platform public-ID matching while retaining internal key/facts; occupied conflicts fail safely with existing redacted LibraryProjectionException/invalid_identity.

### RED before production correction

Added actual legacy JSON + LibraryMigration fixtures and ran:

    dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~MigratedPublicIdentitySurvivesProductMetadataChanges|FullyQualifiedName~EnrichedProductKeyOccupiedByDifferentCardFailsWithoutCommit|FullyQualifiedName~PublicIdentityNeverMatchesAcrossPlatforms|FullyQualifiedName~PublicIdentityIsCaseSensitiveAndNeverMatchesByTitle" --verbosity minimal

Exit1: Failed3, Passed2, Skipped0, Total5. Exact failure evidence:

- MigratedPublicIdentitySurvivesProductMetadataChanges(oldProductId:"", scannedProductId:"123", expectedKey:"legacy:steam_123"): PenguinLauncher.Services.Library.LibraryStoreException: Library storage operation failed. Stack reaches LibrarySnapshotStore.Validate line201 and LocalLibraryDiscovery.RefreshAsync line17. Newly derived product key inserts another identical public ID.
- Reverse row oldProductId:"123", scannedProductId:"", expectedKey:"123": same LibraryStoreException/duplicate public ID failure.
- EnrichedProductKeyOccupiedByDifferentCardFailsWithoutCommit: Assert.Throws() Failure: No exception was thrown; Expected typeof(LibraryProjectionException). Existing code silently updated the other card instead of rejecting ambiguity.

The two boundary tests already passed before the change and are characterization: identical publicId across different platforms fails atomically rather than merging, and differently cased public IDs with the same title remain separate. No compilation failures are used as RED evidence.

### Minimal implementation and GREEN

LocalLibraryDiscovery now indexes established (Platform, exact PublicId) identities, prefers the established internal key when matching an incoming same-platform public ID, and keeps the index current for newly accepted cards in the same transaction. If the incoming derived key is occupied by a different existing key, it throws the existing redacted invalid_identity exception before durable commit. It does not rekey memberships/installations, match names, fold case, merge platforms, or change provider canonicalization.

Command:

    dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~LocalLibraryDiscoveryTests|FullyQualifiedName~GameScannerServiceTests|FullyQualifiedName~LibraryMigrationTests|FullyQualifiedName~LibraryProjectionTests|FullyQualifiedName~LibrarySnapshotStoreTests" --verbosity minimal

Initial GREEN175/175. Added a passing characterization row with synthetic pre-existing AuthenticatedLibrary membership on the migrated internal key (not a retroactive RED claim). Final GREEN exit0:
    Passed! - Failed: 0, Passed: 176, Skipped: 0, Total: 176.

Regression assertions cover two successive refreshes, exactly one card, unchanged public/internal identity, enriched or retained original PlatformGameId, metadata fallbacks, attached installed observation, retained A/B inferred hints, no ownership promotion, existing authenticated A membership retained where seeded, unchanged legacy bytes, and exact committed library byte equality on occupied-key rejection. Cross-platform rejection retains prior eligible membership; title/case separation creates separate cards.

### Fresh full matrix after final code/tests and formatting

| Directory | Command | Exit/result |
| --- | --- | --- |
| Worktree root | dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | 0; 573 passed, 0 failed/skipped |
| src/penguinlauncher-ui | npm test -- --reporter=dot | 0; 169 passed in9 files |
| src/penguinlauncher-ui | npm run typecheck | 0; application/test TypeScript projects pass |
| src/penguinlauncher-ui | npm run build | 0; 1,988 modules; existing bundle filenames |
| Worktree root | dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | 0; 0 warnings/errors |
| Worktree root | dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | native/tool2; baseline165 WHITESPACE, Program70/LaunchManager95, other kinds0 |
| Worktree root | git diff --check 01169f6 | 0 after generated drift restoration |

Full formatter native exit captured immediately in $task4FormatExit = $LASTEXITCODE before conversions/counting, then explicitly exited. Program remains in the full diagnostic report; no baseline files reformatted.

Additional changed-file formatter:

    dotnet format PenguinLauncher.sln --verify-no-changes --include src/PenguinLauncher/Services/Library/LocalLibraryDiscovery.cs tests/PenguinLauncher.Tests/Library/LocalLibraryDiscoveryTests.cs --verbosity minimal

Exit0, no output; native exit captured immediately and explicitly exited. Mechanical formatting was restricted to the two changed C# files.

UI build again produced only known CR and whitespace-only CSS-template-string drift. Normalized comparisons of generated index.html and index-B_76knR7.js to HEAD both returned True before restoration. Used apply_patch to restore only proven drift; no substantive artifacts discarded and no generated changes included.

### Changed files/self-review/remaining limits

- src/PenguinLauncher/Services/Library/LocalLibraryDiscovery.cs: eight focused identity-selection/index lines.
- tests/PenguinLauncher.Tests/Library/LocalLibraryDiscoveryTests.cs: six cases (three metadata-transition/membership rows, occupied-key failure, cross-platform collision, exact-ID/title boundary).
- This durable report and matching .superpowers task-4-report.md: appended fix evidence.

Self-review inspected actual complete diff. Tuple string comparison is exact/case-sensitive and platform scoped. Identity selection precedes seen/metadata/install/hint mutation, preserving attached key references. Occupied-key error occurs inside the atomic store decision and leaves committed bytes unchanged. New hints remain Inferred; authenticated memberships are retained rather than rewritten/promoted. No migration/store/projection/protocol/provider/DI changes were made for this fix.

Important finding addressed; independent re-review remains controller-owned. No unresolved correctness concern from self-review. The physical inaccessible/unready-drive limitation remains explicit: discovery tests use injected Unknown rather than real drive/ACL faults. No real drives/sessions/ACLs/processes manipulated. Provider counters remain assigned to Task6; no future-provider contract invented.
