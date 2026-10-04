# Task 2: atomic library persistence

Status: implemented and self-reviewed; independent review is owned by the controller.
Date: 2026-10-05 (Asia/Amman).
Worktree: C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation.
Task baseline: ccccf44ce4f0cc32cfa83c21634b790b0f66eb0f.

## Delivered behavior

The store implements the approved ILibrarySnapshotStore and ILibraryFileSystem contracts. Fixed paths are library-v1.json, library-v1.backup.json and library-v1.lock under a required absolute injectable root. Both readers and writers acquire the per-instance semaphore and exclusive FileShare.None file lock, with one five-second acquisition deadline measured by the injected TimeProvider. Different instances re-read the latest disk document while locked; transactions preserve concurrent account updates.

Updates validate the complete document and its references, reject caller revision/schema reassignment, increment the committed revision once, serialize UTF-8 camelCase JSON with string enums, write/flush a fresh GUID staging file, then use File.Replace or first-commit same-volume File.Move. Returned committed snapshots are detached before replacement; no committed in-memory cache exists. Returning the exact unchanged callback input skips the write and revision increment. Cancellation is checked before replacement; late cancellation and cleanup/lock-release I/O faults cannot hide an already committed result.

Primary corruption or absence recovers a valid backup with recovered_backup. Repair replaces a corrupt primary without making corrupt bytes the backup. Both-corrupt files fail closed and stay untouched. A newer primary schema is detected before schema-specific fields and any older backup are considered. Abandoned staging files are ignored, and deletion is restricted to staging files owned by that filesystem instance.

Store validation covers nonnegative revision/generation, nondefault arrays, null/malformed records, valid enum values, nonempty identity/provider/subject/account fields, case-sensitive product keys and public IDs, duplicate games/installations/bindings/membership tuples/health, matching membership binding/account/platform/subject, inferred records without binding/subject, game/binding references, and UTC timestamps. Required JSON constructor fields are enforced. Account existence remains catalog/coordinator scope, as confirmed by the controller.

IAsyncDisposable drains outstanding calls, rejects new calls, and disposes the semaphore after outstanding calls release their locks. No provider, integration, scanner, UI, legacy-state or dependency change was made.

## TDD evidence

All commands below ran from the worktree root unless marked UI. Compilation mistakes and fixture errors are explicitly excluded from behavioral RED evidence. Tests use only synthetic documents and TemporaryDirectory roots; no personal library/vendor/session data or application process was accessed.

1. Initial compiling skeleton:
   Command: dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibrarySnapshotStoreTests --verbosity minimal
   First invocation had a missing Xunit using (CS0246 Fact); corrected the test import without implementing behavior. This was not behavioral RED.
   Behavioral RED invocation: exit 1, failed 1 / passed 0 / total 1.
   FailedReplacePreservesCommittedSnapshot:
   "Assert.Throws() Failure: Exception type was not an exact match"
   "Expected: typeof(PenguinLauncher.Services.Library.LibraryStoreException)"
   "Actual: typeof(System.NotImplementedException)"
   Expected because the compiling store stub had no transaction implementation. The test seeded real temporary primary bytes at revision 1, injected replacement failure, and required storage_write_failed, unchanged bytes and revision 1 on re-read.
   GREEN after implementing minimal transaction/filesystem: same command exit 0, passed 1 / total 1. Temporary unread-timeProvider skeleton warning was removed when deadlines were implemented.

2. Recovery/contention/validation group:
   Command: dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibrarySnapshotStoreTests --verbosity minimal
   RED: exit 1, failed 35 / passed 9 / total 44.
   Relevant failures:
   CorruptPrimaryRecoversLastValidBackup: raw JsonException for truncated primary.
   BothFilesCorruptAreUntouched: raw JsonException rather than storage_corrupt.
   NewerSchemaCannotBeOverwritten (two cases): "No exception was thrown".
   InvalidBindingsAreRejected (24 cases): accepted invalid data or failed unsafely rather than storage_corrupt.
   CallerCannotAssignRevisionOrSchema (two initial cases): "No exception was thrown".
   LockDeadlineIsBounded: expected LibraryStoreException, actual TimeoutException after advancing fake clock to five seconds.
   CaseSensitiveProductIdsAndMultipleOwnersRoundTrip: expected camelCase schemaVersion absent (PascalCase JSON).
   RepairPreservesLastValidBackup: raw JsonException.
   ReadFailureHasSafeCode: raw IOException containing synthetic private text.
   CommittedResultSurvivesLateCancellationOrCleanupFailure(cleanupFailure: True): raw cleanup IOException after commit.
   Each failed for the intended missing store behavior. The nine already-correct cases (real filesystem concurrency, stage/flush boundary failures, unchanged-input no-op, abandoned staging, pre-commit cancellation, late cancellation without cleanup fault, initial replacement fault) were characterization, not fabricated RED.

3. Persisted validation, deadline and disposal:
   Command: dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~DisposalDrains|FullyQualifiedName~RelativeRoot|FullyQualifiedName~InProcessLock|FullyQualifiedName~MissingPrimary|FullyQualifiedName~InvalidPersisted' --verbosity minimal
   Initial result: exit 1, failed 28 / total 28. Behavioral failures included accepting relative root, returning revision 0 instead of recovered backup revision 7, accepting malformed persisted records, and waiting past fake-clock deadline.
   Two invalid RED results were diagnosed with systematic-debugging:
   - The disposal stub threw before the test's finally was entered, leaving its paused transaction locked; TemporaryDirectory cleanup masked NotImplementedException with IOException. Moved stub invocation inside the test try/finally.
   - A default ImmutableArray cannot be serialized by the test seeding helper. Its persisted-input result was a fixture error, not store RED. Replaced that seed with literal JSON missing the arrays. Subsequent passing missing-array read is characterization supported by the independent malformed-update RED.
   Disposal behavioral RED after fixture fix:
   Command: dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~DisposalDrains --verbosity minimal
   exit 1, failed 1 / total 1, NotImplementedException from DisposeAsync; paused transaction correctly released by test finally.
   After recovery/validation/deadline/disposal implementation, focused suite: exit 1, passed 73 / failed 1 / total 74; sole failure was the default-array seeding fixture just described.

4. Owned staging:
   Command: dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~FileSystemDeletes --verbosity minimal
   RED: exit 1, failed 1 / total 1, FileNotFoundException reading the seeded primary after DeleteStaged(primary) incorrectly deleted it.
   Implemented ownership tracking and restricted cleanup to its owned staging paths. Later focused GREEN includes this case.

5. JSON parsing edge cases discovered in self-review:
   Command: dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~MalformedJson|FullyQualifiedName~NewerSchemaIsDetected' --verbosity minimal
   RED: exit 1, failed 3 / passed 4 / total 7.
   Nonnumeric and null schema: expected LibraryStoreException, actual InvalidOperationException ("requires an element of type 'Number'").
   Missing revision with otherwise populated fields: "No exception was thrown".
   Guarded numeric schema probing and enabled RespectRequiredConstructorParameters. Four already-correct raw-JSON/newer-schema cases were characterization.
   GREEN: dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibrarySnapshotStoreTests --verbosity minimal
   exit 0, passed 81 / total 81, no compiler warnings.

6. Lock release and caller cancellation:
   Command: dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~LockReleaseFailure|FullyQualifiedName~CallerCancellation' --verbosity minimal
   RED: exit 1, failed 1 / passed 1 / total 2.
   LockReleaseFailureCannotHideDurableCommit: raw IOException from lease disposal overrode a completed durable update.
   Caller cancellation while waiting already passed, correctly raising OperationCanceledException.
   Implemented safe lock cleanup without hiding the durable outcome.
   GREEN: dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibrarySnapshotStoreTests --verbosity minimal
   exit 0, passed 83 / total 83, no warnings.
   Added a final independent schema=1/revision=999 reassignment case as passing characterization; the final full suite includes all 84 store cases.

## Final full verification matrix

Completed after final code/tests; no subsequent production/test changes.

| Working directory | Exact command | Result |
| --- | --- | --- |
| Root | dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | exit 0; 488 passed, 0 failed, 0 skipped (404 Task-1 baseline + 84 store cases) |
| src/penguinlauncher-ui | npm test -- --reporter=dot | exit 0; 169/169 tests, 9/9 files |
| src/penguinlauncher-ui | npm run typecheck | exit 0 |
| src/penguinlauncher-ui | npm run build | exit 0; Vite 1988 modules; existing index-B_76knR7.js/index-npkNKYyz.css artifact names |
| Root | dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | exit 0; 0 warnings, 0 errors |
| Root | dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | exit 2; exactly 165 pre-existing WHITESPACE diagnostics: Program.cs 70, LaunchManagerService.cs 95 |
| Root | git diff --check | exit 0 after proven generated drift restoration |
| Root | git diff --cached --check | exit 0 |
| Root | changed-file formatter command below | exit 0 |

Changed-file formatting, run both before full verification and after restoration:

dotnet format PenguinLauncher.sln --verify-no-changes --include src/PenguinLauncher/Services/Library/ILibrarySnapshotStore.cs src/PenguinLauncher/Services/Library/LibraryFileSystem.cs src/PenguinLauncher/Services/Library/LibrarySnapshotStore.cs tests/PenguinLauncher.Tests/Library/LibrarySnapshotStoreTests.cs tests/PenguinLauncher.Tests/Fixtures/FaultingLibraryFileSystem.cs tests/PenguinLauncher.Tests/Fixtures/ManualLibraryTimeProvider.cs --verbosity minimal

Full formatter diagnostics were captured in a PowerShell variable, grouped by file/code for inspection, and the native exit 2 was preserved. No Task-2 file appeared. Existing nine npm advisories remain historical baseline evidence; no dependency install/audit/remediation was performed in this task.

## Generated artifact verification

UI build introduced only HTML CR/newline drift and five whitespace-only lines inside the existing JavaScript CSS string. Initial git diff --check exposed those artifacts, so that initial transient check was not passing. Inspected the actual diff and compared UTF-8 content to committed HEAD after removing CR and whitespace-only line indentation (no other normalization). Both were equal:
- index.html normalized SHA256: 98079C4C671271A423CE3641A8C3AF4C9C022C6DCAD38DDBBB93BE9FC6B028F3
- index-B_76knR7.js normalized SHA256: 6FBE24D90BAFFFE7202D11313659D47229E51F1EA9F089DD093566137A64E7D2

The first comparison attempt used PowerShell's default text encoding and newer .NET hash APIs unavailable in Windows PowerShell; it was rejected before any restoration. Explicit UTF-8 eliminated the encoding mismatch (HEAD/work both 348000 normalized JS characters), and SHA256.Create().ComputeHash produced the verified hashes above. Restored only these proven generated differences using apply_patch, then fresh git diff --check / cached check passed and git diff -- wwwroot was empty. No substantive generated artifact or unrelated edit was discarded.

## Files

- src/PenguinLauncher/Services/Library/ILibrarySnapshotStore.cs
- src/PenguinLauncher/Services/Library/LibraryFileSystem.cs
- src/PenguinLauncher/Services/Library/LibrarySnapshotStore.cs
- tests/PenguinLauncher.Tests/Fixtures/FaultingLibraryFileSystem.cs
- tests/PenguinLauncher.Tests/Fixtures/ManualLibraryTimeProvider.cs
- tests/PenguinLauncher.Tests/Library/LibrarySnapshotStoreTests.cs
- docs/superpowers/reports/library-foundation/task-2.md (durable report)
- .superpowers/sdd/2026-10-05-library-foundation/task-2-report.md (controller handoff, ignored evidence directory)

## Self-review and concerns

Read the staged production diff and tests against the task contracts. Confirmed fixed filenames, absolute root, one shared lock-acquisition budget, gate release on all acquisition failures, real temporary-filesystem two-instance update coverage, last-valid backup preservation, no cached revision publication, cancellation boundary, detached result, no-op behavior, safe typed errors without raw inner exceptions, and owned-stage cleanup. Mentally checked wrong backup branch, omitted cancellation/validation, missing revision increment, incorrect membership identity and failed commit publication: covering tests exercise these mutations.

Self-review fixes are covered by recorded behavioral RED/GREEN: required JSON fields/type guard and post-commit lease-disposal failure. Fixed fixture problems without changing correct production behavior to manufacture failures. No unresolved implementation concern. FileShare.None retry specifically recognizes Windows sharing/lock violations (32/33), consistent with the Windows application environment. Power-loss certification and live provider compatibility are outside the synthetic filesystem fault tests and this foundation task.

Controller will conduct independent review after this focused commit. Pre-existing full formatter failures and npm advisories remain reported, unmodified.
