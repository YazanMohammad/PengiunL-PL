# Task 5: bounded account-scoped sync coordination

Base: 5af11086eef2a48f5b8b708523054db1b100bbc8.
Worktree: C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation.
Branch: feature/library-foundation.
Scope: Task 5 only. Independent task review remains controller-owned.

## Implemented

- ILibraryProvider contract, immutable page records, safe provider/operation exceptions. Providers measure parsed bytes and must promptly honor cancellation. Complete terminal pages alone authorize snapshot replacement; identity and revision apply to every page.
- LibrarySyncPolicy (explicitly listed in the Task 5 file map) holds two-minute overall and thirty-second call deadlines, two total transient retries, two physical concurrent binding slots, 100,000 staged distinct products, 10,485,760 parsed bytes per page, and newest 100 finished operations.
- Lifecycle-owned coordinator admissions, private staging, transaction-time account/generation checks, binding-specific membership replacement, durable health summaries, passive status, disconnect, restart interruption, and shutdown/disposal.
- Request tokens apply to the requesting admission/wait; shared work uses coordinator/binding cancellation and deadlines. Duplicate requests reuse the same operation. Binding ownership precedes worker execution.
- Administrative semaphore serializes admissions, startup, disconnect, and shutdown snapshots. Workers never acquire it. The real store transaction is the sole publication/invalidation boundary. Cancellation callbacks execute outside coordinator locks. Durable invalidation happens before cancellation.
- Provider tasks that ignore cancellation are finalized logically at deadline but retain physical slots and binding exclusion until drained/observed; a repeated request receives typed sync_draining. No retry overlaps a still-running provider task.
- Operation status remains failed if snapshot replacement or subsequent health persistence fails. Status overlays the terminal operation when persisted health still says active, and safely reports interruption if that operation has been evicted.
- No production provider, authentication, credentials, endpoint, Connect flow, DI integration, or vendor-session/process work. Synthetic tests establish the contract only.

## Controller ruling / limits

The controller explicitly approved retaining physical capacity and binding exclusion while draining a non-cooperative provider. A permanently cancellation-ignoring provider can delay DisposeAsync indefinitely; there is no claim that arbitrary managed tasks can be forcibly terminated. StopAsync allows its caller to stop waiting via its own token while disposal continues to own/drain work. Future connectors require their own cancellation-cooperation validation.

Provider exception public codes are authentication_required, rate_limited, provider_unavailable, network_error, and provider_failed (fallback). Raw/unknown strings become provider_failed. Authentication failures never retry. Expected admission errors include account_not_found, provider_unavailable, connection_required, coordinator_stopped, and sync_draining.

Retry budget is shared across the entire sync, not reset per page. Fallback delays are 250ms then 500ms; Retry-After is honored up to the remaining overall budget. Product IDs and public IDs remain ordinal/case-sensitive; there is no title-based identity resolution or future connector canonicalization. Provider PlatformGameId metadata remains intact.

## TDD evidence

Commands ran at the worktree root. Real temporary LibrarySnapshotStore instances back all sync assertions, with synthetic account catalog/provider boundaries and the reused ManualLibraryTimeProvider. A wrapper pauses before entering the store transaction for lifecycle races. Tests do not access personal AppData, vendor files, credentials, processes, or real sign-in. Ten-second wall-clock watchdogs only bound broken test coordination; tested deadline/retry behavior uses explicit fake-time advancement, and provider barriers have deterministic release in cleanup.

### Initial contract RED, separately identified

Command:
    dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibrarySyncCoordinatorTests --verbosity minimal

Exit 1; failed 1, passed 0.
PartialSecondPageCannotReplaceLastGoodSnapshot initially reached the compiling coordinator skeleton and threw System.NotImplementedException at StartSyncAsync. This was contract-only evidence; it is not claimed as staging behavior RED. Unread constructor parameter warnings were confined to this temporary skeleton.

### Actual missing staging behavior RED

Same command, exit 1; failed 1, passed 0.
PartialSecondPageCannotReplaceLastGoodSnapshot:
    Assert.Equal() Failure: Strings differ
    Expected: "failed"
    Actual:   "succeeded"

The no-op compiling coordinator incorrectly reported success without staging/fetching. The test also requires unchanged X membership and LastSuccessAt, safe provider_unavailable failure, no persisted partial Y, and the actual null/next cursor sequence.

After implementing staging plus complete-snapshot transaction:
Same command, exit 0; passed 1, failed 0.

### Pagination / limits / retries / deadline RED

Same command, exit 1; failed 14, passed 5, total 19.
Meaningful failures before policy implementation:
- revision changed, wrong authenticated subject, conflicting duplicate, excessive bytes/products, negative byte size: expected failed, actual succeeded (or missing expected safe failure category).
- malformed null title: expected page_invalid, actual storage_corrupt from the existing store.
- default products: expected page_invalid, actual sync_failed.
- repeated cursor and complete page with cursor: expected pagination_invalid, actual sync_failed after an unexpected synthetic extra fetch.
- AccountReadFailureDoesNotCommitOrDelete: expected legacy_state_corrupt, actual sync_failed.
- ThirdTransientFailureStops: expected 3 calls, actual 1.
- RetryAfterHonoredWithinTwoMinuteBudget: expected succeeded, actual failed.
- ThirtySecondCallDeadlineCancels: watchdog OperationCanceledException because no call deadline completed the operation; cleanup releases the provider.

Honest passing characterization in this run: successful two-page commit (including blank non-null title and PlatformGameId), partial terminal rejection, exact 10,485,760-byte page, authentication failure without retry, and original partial-second-page failure. These were not deliberately broken.

After policy/validation implementation:
Same command, exit 0; passed 19, failed 0.

### Lifecycle RED

Command:
    dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibrarySyncLifecycleTests --verbosity minimal

Initial run exit 1; failed 7, passed 4, total 11. Disconnect methods were still skeletons; these NotImplemented exceptions were not accepted as final behavioral evidence. The initial concurrency assertion only inspected pending state and was strengthened to require both actual running operations.

Behavioral rerun exit 1; failed 8, passed 3, total 11:
- InvalidationAfterLastPageBeforeCommitWins(disconnect): expected not succeeded, actual succeeded.
- SameBindingReturnsSameOperationId: Assert.Single failure; 8 different operation IDs.
- ShutdownCancelsAndObservesAllWork: expected cancellation true, actual false.
- RestartMarksInterruptedWithoutProviderCalls: expected null ActiveOperationId, actual old.
- Finished101EvictsOldest: expected null old operation, actual retained succeeded operation.
- DisconnectKeepsCachedGamesAndIsIdempotent: expected generation 1, actual 0.
- RequestCancellationDoesNotCancelSharedWork: expected duplicate operation ID, actual different ID.
- OnlyTwoProvidersRunConcurrently: expected running, actual pending.

Passing characterization: different-account atomic commits, reconnect generation rejection, and profile deletion rejection. They were already enforced by the staging transaction.

After lifecycle implementation:
    dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~LibrarySyncCoordinatorTests|FullyQualifiedName~LibrarySyncLifecycleTests' --verbosity minimal
Exit 0; passed 30, failed 0.

### Failure truthfulness / total retry / safe-code RED

Same combined command, exit 1; failed 3, passed 35, total 38:
- FailedReplacementCannotReportSuccessOrLoseLastGood: expected refresh_failed, actual syncing (failed health replacement left persisted active ID).
- RetryBudgetIsSharedAcrossPages: expected failed, actual succeeded (per-page retry counter).
- ProviderExceptionCannotPublishRawResponseAsCode: expected provider_failed, actual "Bearer private vendor response".

Root causes were traced to GetStatus using persisted active health alone, retry counter scope, and unrestricted exception code forwarding. Fixes respectively overlay terminal state, keep retry budget on owned work, and normalize provider failure categories.

Other additions in this run passed as characterization: complete empty replacement retains other owner/installations, overall Retry-After deadline, controlled ignoring-provider drain/late fault, queued two-minute deadline, and failed disconnect replacement preserving generation/uncancelled provider work.

After fixes, same command exit 0; passed 38, failed 0.

### Admission classification RED / final focused GREEN

Same combined command, exit 1; failed 1, passed 44, total 45:
ExpectedAdmissionRejectionsAreTypedAndDoNotFetch(wrong_provider):
    Expected: "provider_unavailable"
    Actual:   "connection_required"

A connected binding pointing to an absent provider must be unavailable even if some other provider supports that platform. Split this branch from an unconnected supported account.

Additional characterization: exactly 100,000 products persist without truncation; unknown account, unsupported platform, disconnected account reject without provider calls; disconnect cancellation observes durable generation invalidation; already-committed sync survives subsequent disconnect as cache.

Final focused GREEN:
Same combined command, exit 0; passed 45, failed 0, duration 2 seconds.

## Full verification after final behavioral code and scoped formatting

| Directory | Command | Exit/result |
| --- | --- | --- |
| Worktree root | dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | 0; 618 passed, 0 failed/skipped |
| src/penguinlauncher-ui | npm test -- --reporter=dot | 0; 169 passed in 9 files |
| src/penguinlauncher-ui | npm run typecheck | 0; both application/test TypeScript checks |
| src/penguinlauncher-ui | npm run build | 0; 1,988 modules; existing bundle filenames |
| Worktree root | dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | 0; 0 warnings/errors |
| Worktree root | dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | native 2; existing 165 whitespace diagnostics, Program 70 / LaunchManager 95 |
| Worktree root | git diff --check | 0 after generated drift restoration |

Full formatter command was rerun to obtain visible grouping because the first PowerShell capture returned exit 2 without printed summary. The second explicitly set ErrorActionPreference=Continue, captured native LASTEXITCODE immediately into task5FormatExit before grouping output, then explicitly exited it. Native exit 2; Program 70, LaunchManager 95, no other diagnostics. No unrelated formatting fixes or dependency changes.

Changed-file formatting:
    dotnet format PenguinLauncher.sln --verify-no-changes --include src/PenguinLauncher/Services/Library/ILibraryProvider.cs src/PenguinLauncher/Services/Library/LibrarySyncCoordinator.cs src/PenguinLauncher/Services/Library/LibrarySyncPolicy.cs tests/PenguinLauncher.Tests/Fixtures/ScriptedLibraryProvider.cs tests/PenguinLauncher.Tests/Fixtures/ManualLibraryTimeProvider.cs tests/PenguinLauncher.Tests/Library/LibrarySyncCoordinatorTests.cs tests/PenguinLauncher.Tests/Library/LibrarySyncLifecycleTests.cs --verbosity minimal
Exit 0, no output. Native LASTEXITCODE captured immediately and explicitly exited. The preceding formatter mutation was restricted to exactly these seven task files.

UI build generated only known CR and blank CSS-template-line whitespace drift. Normalized comparisons of both wwwroot/index.html and assets/index-B_76knR7.js to HEAD returned True before apply_patch restored the reversed, inspected generated diff. No generated files remain changed.

No configured ESLint/E2E command exists. No real vendor support or native sign-in was tested.

## Files / self-review

- Services/Library/ILibraryProvider.cs: contracts and safe errors.
- Services/Library/LibrarySyncPolicy.cs: explicit pinned limits.
- Services/Library/LibrarySyncCoordinator.cs: admissions, complete snapshots, deadlines/retries, lifecycle and status.
- Fixtures/ScriptedLibraryProvider.cs: synthetic provider/catalog and transaction-entry barrier wrapper.
- Fixtures/ManualLibraryTimeProvider.cs: test-only timer-due observation, enabling exact retry scheduling assertions without sleeps.
- Library/LibrarySyncCoordinatorTests.cs and LibrarySyncLifecycleTests.cs: 45 cases plus shared temporary snapshot fixture.
- This durable report and matching .superpowers/sdd/2026-10-05-library-foundation/task-5-report.md.

Self-review checked lock ordering, lifetime ownership, failures during replacement and health persistence, public/internal identity collisions, terminal result versus physical drain, admission/shutdown exclusion, and generated artifact scope. Background work is registered before execution, has an observed catch boundary, and shutdown awaits its owned tasks. Active ownership is retained during non-cooperative drain, while completed workers remain owned until a subsequent admission discards completed tasks or shutdown awaits them. Provider callbacks are invoked outside locks. Success is published only after the store confirms durable replacement; late cancellation cannot undo that success.

The coordinator is a single 323-line file with the planned responsibility; its size was flagged to the controller before implementation. No unplanned helper service or dependency was introduced. Persistent storage failure necessarily prevents updating durable failure health; in-memory operation/status remain truthful and restart marks the retained active marker interrupted. No unresolved implementation correctness concern from self-review; independent review is the next gate.

## Review fix round 1: publish deadline outcome before health cleanup

Base: 60e35b1e17ed611d2cfc5efea4540f551b06cff4.
Independent review identified that failure-health UpdateAsync(..., default) was awaited before terminal operation publication. Source inspection confirmed the uncancelled cleanup could block behind the store transaction gate and delay a logically expired operation indefinitely relative to its deadline. The requested correction is valid for both provider-call timeout and pending-work overall timeout.

### RED before correction

Command at worktree root:
    dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~DeadlineIsTerminalBeforeBlockedHealthCleanup' --verbosity minimal

Exit 1; failed 2, passed 0, total 2 (185 ms):
- ProviderDeadlineIsTerminalBeforeBlockedHealthCleanup: Assert.Equal failure, Expected "failed", Actual "running".
- QueuedOverallDeadlineIsTerminalBeforeBlockedHealthCleanup: Assert.Equal failure, Expected "failed", Actual "pending".

Both tests use the existing GatedLibraryStore to block the failure-health update before store entry. They wait for that barrier, then inspect the operation without releasing cleanup. Provider-call expiry uses 30 seconds of manual time; queued expiry uses two minutes while two non-cooperative synthetic provider tasks continue owning the physical slots. This is actual behavioral RED, with no production mutation to manufacture failure.

### Correction and covering assertions

Moved failure-health persistence after terminal operation publication in RunAsync's finally block. Failure paths retain active binding ownership while persistence and provider drain finish. Successful commits preserve their existing immediate ownership-release behavior. Slot release and final binding release remain after cleanup and late-task observation.

The two new tests assert:
- Failed state, exact safe timeout code, and FinishedAt equal the injected deadline before cleanup is released.
- Repeated same-binding admission returns sync_draining during blocked cleanup.
- Third work stays pending behind two physical slots, with only two provider calls and cached X membership unchanged.
- Controlled late provider faults are drained; shutdown waits for owned cleanup/draining.
- Shutdown cancellation during cleanup does not rewrite the already-terminal timeout result; no extra provider call or snapshot commit occurs.

No fixture extension was required. The queued test waits for prior failure-health writes to finish before arming its next-update barrier, avoiding interference from the first two timed-out workers.

### Focused GREEN

    dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~LibrarySyncCoordinatorTests|FullyQualifiedName~LibrarySyncLifecycleTests' --verbosity minimal

Exit 0; passed 47, failed 0, skipped 0 (2 seconds).

### Fresh full matrix after final behavioral edit and scoped formatting

| Directory | Command | Exit/result |
| --- | --- | --- |
| Worktree root | dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | 0; 620 passed, 0 failed/skipped |
| src/penguinlauncher-ui | npm test -- --reporter=dot | 0; 169 passed in 9 files |
| src/penguinlauncher-ui | npm run typecheck | 0; application/test projects pass |
| src/penguinlauncher-ui | npm run build | 0; 1,988 modules; existing artifact names |
| Worktree root | dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | 0; 0 warnings/errors |
| Worktree root | dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | native 2; baseline 165 diagnostics only, Program 70 / LaunchManager 95 |
| Worktree root | git diff --check | 0 after generated drift restoration |

Changed-file verification:
    dotnet format PenguinLauncher.sln --verify-no-changes --include src/PenguinLauncher/Services/Library/LibrarySyncCoordinator.cs tests/PenguinLauncher.Tests/Library/LibrarySyncLifecycleTests.cs --verbosity minimal

Exit 0, no output. Mechanical formatting was restricted to these two files. For both full and scoped formatter commands, native LASTEXITCODE was captured immediately into task5FixFormatExit and explicitly exited. Full diagnostics were grouped only after capture; no new file diagnostics appeared.

UI-generated index.html and index-B_76knR7.js each compared normalized-equal to HEAD (True) before restoration. Inspected diff confirmed only the known CR/blank CSS-template-line whitespace drift, restored using apply_patch. No generated artifact changes remain.

### Self-review / scope / remaining concerns

Only LibrarySyncCoordinator.cs and LibrarySyncLifecycleTests.cs changed behavior/tests, plus appended evidence in this durable report and its ignored task-5-report.md counterpart. Reviewed the final diff to confirm single terminal publication, one finished-operation eviction entry, failure-only health cleanup, preserved physical slot/binding exclusion, caught cleanup failures, and observed provider tasks before slot release. No API/DI, provider contract, stored document model, successful-status race, or unrelated cleanup changes.

The previously documented limitation for permanently cancellation-ignoring providers remains: disposal retains ownership and can wait for a contract-violating provider. The review's minor successful-status read/commit race remains explicitly deferred to the controller's final triage, outside this bounded correction. The important deadline-finalization finding is addressed; independent scoped re-review remains the next gate.
