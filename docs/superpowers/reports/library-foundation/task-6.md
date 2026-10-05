# Task 6 — production library endpoints and deletion lifecycle

Status: DONE. Scope: Task 6 only; implementation is ready for the controller's independent review.

Worktree: C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation
Branch: feature/library-foundation
Parent/base: b195c1ac9d61a86856e37ad71de6ad01187d6571

## Implementation

Added the five actual /api/library routes: GET status, GET accounts, POST account sync, GET operation, POST account disconnect. Responses use the existing library DTOs and camelCase/enum JSON conventions. Stored profiles are read passively through IStoredAccountCatalog; SessionBackupPath is always null in their API copy. Start-sync returns 202 and its operation, with a Location pointing to the operation route. Duplicate active starts reuse the operation ID. Unknown accounts/operations return typed 404 errors; absent provider, absent connection, stopped coordinator, and draining work return fixed safe 409 errors. Disconnect is idempotent for an existing account without a binding.

Extended the existing AddLibraryServices registration with one singleton LibrarySyncCoordinator also registered as that same hosted instance. Production ILibraryProvider enumeration stays empty through DI's normal empty-enumeration behavior; no provider, authentication, connection endpoint, vendor session flow, or fake production connector was added. Program maps the actual library extension.

Library handlers own their error boundary and return LibraryError with fixed safe text. The touched game handlers handle typed library projection, storage, and passive legacy-read failures locally, preserving game-array response behavior. Unrelated global middleware and other account exception handlers were not rewritten.

DELETE /api/accounts/{id} first resolves a stored profile passively, durably disconnects all its bindings through the existing coordinator/store generation boundary, and only then calls the existing AccountSwapperService.RemoveAccountAsync workflow. Unknown profiles do not call vendor discovery/removal. A failed or throwing profile removal returns 422 profile_deletion_failed with “Profile removal failed; library refresh remains disabled.” Cached memberships remain and bindings stay disconnected. Failed invalidation prevents profile removal altogether.

The new LibraryApiFixture uses the actual production extension methods, real local API boundary, legacy exception middleware ordering, real temporary snapshot/legacy storage, actual service registration, synthetic local scanner and provider, manual clock, and rejecting vendor/session boundaries. Its only permitted vendor-boundary behavior is a test-configured removal callback for deletion assertions. It maps no launch route and constructs no native vendor scanner/swapper/process. GuardApiFixture received only the services needed for its deletion route's new DI signature, with explicitly documented no-I/O sentinels; no successful request uses that guard fixture.

## TDD and focused verification

### Endpoint compile/skeleton prerequisite — not behavioral RED

Exact command:

`dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibraryEndpointsTests --verbosity minimal`

Exit 1: CS1061 because WebApplication did not yet have MapLibraryEndpoints. Also xUnit1013 warned about a public assertion helper. Added an empty endpoint extension solely to compile the future route contract and made the assertion helper internal. This compile failure is not claimed as behavioral RED.

### Endpoint behavioral RED

Same exact command as above; exit 1.

Output: Failed 10, Passed 2, Skipped 0, Total 12.

Expected missing behaviors:
- RealGameReadDoesNotCallLegacyDiscoveryOrProvider, StoredAccountsReadDoesNotCapture and DisconnectExistingUnboundAccountIsIdempotent: expected 200, actual fallback 404.
- NoProviderIs409 and UnconnectedAccountIs409: expected 409, actual fallback 404.
- SyncIs202WithReusableOperationId: expected 202, actual fallback 404.
- ProductionRegistrationContainsNoOnlineProvider: no LibrarySyncCoordinator service registered.
- UnknownOperationIs404 and both UnknownAccountIs404 cases reached fallback 404 rather than the future typed payload.

Missing-token rejection and existing-game-array behavior already passed as characterization, not fabricated RED. During the RED assertions I inspected LocalApiBoundary and corrected an initial Vary expectation: the existing policy varies only on Origin for a validated development origin, not Authorization. The final fixture sends that validated development origin and tests actual no-store plus Vary: Origin responses.

### Endpoint GREEN

Same command; exit 0.

`Passed! - Failed: 0, Passed: 12, Skipped: 0, Total: 12`

### Deletion/security behavioral RED

Exact command:

`dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibraryAccountDeletionTests --verbosity minimal`

Exit 1. Output: Failed 9, Passed 3, Skipped 0, Total 12.

Expected failures:
- DeletionInvalidatesBeforeProfileRemoval: both bindings still Connected with original generations 0 and 4 at the blocked-removal barrier.
- FailedProfileDeletionKeepsSyncDisabled: throwing removal returned 500 and false removal returned 404 instead of safe 422.
- UnknownDeletionIsPassive404: attempted synthetic vendor removal and returned 500.
- FailedInvalidationNeverRemovesProfile and four touched game/deletion legacy-read failure cases: old response shape lacked the required typed code.

The two library profile-failure routes and SyncErrorCannotExposeSecretCanary already passed after route implementation, so they are recorded as characterization.

### Focused lifecycle GREEN

Exact command:

`dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~LibraryEndpointsTests|FullyQualifiedName~LibraryAccountDeletionTests' --verbosity minimal`

Exit 0: Failed 0, Passed 24, Skipped 0, Total 24.

After that GREEN, added passing characterization of actual draining/stopped coordinator responses, provider raw-fault redaction through operation/status routes, and both corrupt snapshots through library/game handlers.

Final focused command:

`dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~LibraryEndpointsTests|FullyQualifiedName~LibraryAccountDeletionTests|FullyQualifiedName~RequestGuardTests' --verbosity minimal`

Exit 0: Failed 0, Passed 130, Skipped 0, Total 130 (32 Task 6 endpoint/deletion cases plus existing request guards).

Tests prove provider calls stay zero on passive library/game reads and explicit local rescan/scan; only explicit sync calls the provider. Local scanner calls stay zero on passive reads and are exactly two after explicit rescan plus POST scan. Rejecting session operations and removal calls remain zero for passive/rescan requests, library accounts null backup path, and legacy state bytes remain unchanged. Provider-operation GET/status reads do not make an additional provider call. The deletion final-page/removal barriers prove both generations become 1 and 5 before removal and the late final page cannot replace cached old membership. Gates are released in finally blocks and the fixture drains its coordinator before temporary-directory cleanup. No timing sleeps were used; waits use bounded ten-second watchdogs.

## Full verification matrix

All checks below were after the last behavioral source/test edits. Working directory is the worktree root unless marked UI. Native exit was captured immediately into a task-specific variable and explicitly returned; npm dependency/advisory changes were not attempted.

| Command | Exit | Output |
| --- | ---: | --- |
| dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | 0 | Failed 0, Passed 652, Skipped 0, Total 652 |
| UI: npm test -- --reporter=dot | 0 | 9 test files passed, 169 tests passed |
| UI: npm run typecheck | 0 | tsc --noEmit and tsc --project tsconfig.test.json --noEmit |
| UI: npm run build | 0 | 1988 modules transformed; Vite build succeeded |
| dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | 0 | Build succeeded; 0 warnings, 0 errors |
| dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | 2 | Existing 165 WHITESPACE diagnostics: Program 70, LaunchManagerService 95, no other diagnostics |
| git diff --check | 0 | No whitespace errors |

Exact matrix invocation wrappers:
- `dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal; $testExit = $LASTEXITCODE; Write-Output "BACKEND_TEST_EXIT=$testExit"; exit $testExit`
- `npm test -- --reporter=dot; $uiTestExit = $LASTEXITCODE; Write-Output "UI_TEST_EXIT=$uiTestExit"; exit $uiTestExit`
- `npm run typecheck; $typecheckExit = $LASTEXITCODE; Write-Output "TYPECHECK_EXIT=$typecheckExit"; exit $typecheckExit`
- `npm run build; $uiBuildExit = $LASTEXITCODE; Write-Output "UI_BUILD_EXIT=$uiBuildExit"; exit $uiBuildExit`
- `dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal; $buildExit = $LASTEXITCODE; Write-Output "RELEASE_BUILD_EXIT=$buildExit"; exit $buildExit`
- Initial full formatter: `dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal; $formatterExit = $LASTEXITCODE; Write-Output "FULL_FORMAT_EXIT=$formatterExit"; exit $formatterExit`
- `git diff --check; $diffExit = $LASTEXITCODE; Write-Output "DIFF_CHECK_EXIT=$diffExit"; exit $diffExit`

Scoped formatting before the matrix:

`dotnet format PenguinLauncher.sln --include src/PenguinLauncher/Endpoints/AccountEndpoints.cs src/PenguinLauncher/Endpoints/GameEndpoints.cs src/PenguinLauncher/Endpoints/LibraryEndpoints.cs src/PenguinLauncher/Services/Library/LibraryServiceRegistration.cs tests/PenguinLauncher.Tests/Fixtures/GuardApiFixture.cs tests/PenguinLauncher.Tests/Fixtures/LibraryApiFixture.cs tests/PenguinLauncher.Tests/Endpoints/LibraryEndpointsTests.cs tests/PenguinLauncher.Tests/Endpoints/LibraryAccountDeletionTests.cs --verbosity minimal; $formatExit = $LASTEXITCODE; Write-Output "FORMAT_EXIT=$formatExit"; exit $formatExit`

Exit 0. Program was excluded to avoid rewriting pre-existing diagnostics. The initial full formatter/grouping showed 166 (Program 71 / LaunchManager 95) because the newly added MapLibraryEndpoints line used the adjacent pre-existing under-indentation. Corrected only that new line's indentation. The final formatter command captured output and native exit before grouping:

```powershell
$ErrorActionPreference = 'Continue'
$formatOutput = dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal 2>&1
$task6FormatExit = $LASTEXITCODE
$diagnostics = @($formatOutput | ForEach-Object { $_.ToString() } | Where-Object { $_ -match 'error WHITESPACE' })
Write-Output "FULL_FORMAT_EXIT=$task6FormatExit"
Write-Output ('WHITESPACE_COUNT=' + $diagnostics.Count)
Write-Output ('PROGRAM_COUNT=' + @($diagnostics | Where-Object { $_ -match 'Program.cs\(' }).Count)
Write-Output ('LAUNCHMANAGER_COUNT=' + @($diagnostics | Where-Object { $_ -match 'LaunchManagerService.cs\(' }).Count)
$formatOutput | ForEach-Object { $_.ToString() } | Where-Object { $_ -notmatch 'error WHITESPACE' }
exit $task6FormatExit
```

Final output: FULL_FORMAT_EXIT=2, WHITESPACE_COUNT=165, PROGRAM_COUNT=70, LAUNCHMANAGER_COUNT=95. This is the original established formatter baseline, not a clean full-formatter claim.

UI build regenerated only the known wwwroot index.html CR/duplicate-CR line drift and five blank CSS-template lines in index-B_76knR7.js. Compared with HEAD first using UTF-8, CR removal, blank-line whitespace normalization, and repeated blank-line normalization for HTML: both normalized-equal True before diff inspection/restoration. The first attempted node inline check failed due PowerShell native quoting; the first PowerShell comparison used the wrong text encoding and returned False; subsequent UTF-8 diagnostics traced HTML's extra CR-created blank line and the corrected normalization proved equality. No content was restored based on a False result. Inspected diffs then confirmed only the documented drift. Restored only those generated artifacts with apply_patch; their git diff/numstat is empty. A briefly misplaced JS blank line during restoration was corrected before the final empty artifact diff check. No production UI bundle changes are in this commit.

## Changed files

- src/PenguinLauncher/Endpoints/LibraryEndpoints.cs
- src/PenguinLauncher/Endpoints/AccountEndpoints.cs
- src/PenguinLauncher/Endpoints/GameEndpoints.cs
- src/PenguinLauncher/Program.cs (one route-map line only)
- src/PenguinLauncher/Services/Library/LibraryServiceRegistration.cs
- tests/PenguinLauncher.Tests/Fixtures/LibraryApiFixture.cs
- tests/PenguinLauncher.Tests/Fixtures/GuardApiFixture.cs (DI adaptation only)
- tests/PenguinLauncher.Tests/Endpoints/LibraryEndpointsTests.cs
- tests/PenguinLauncher.Tests/Endpoints/LibraryAccountDeletionTests.cs
- docs/superpowers/reports/library-foundation/task-6.md
- ignored controller evidence copy: .superpowers/sdd/2026-10-05-library-foundation/task-6-report.md

## Self-review and limits

Read the final handlers, registration, fixture, tests, and focused diff. No outstanding correctness concern identified. The large pre-existing AccountEndpoints file was changed only for deletion and imports; no unrelated account/session exception contract rewrite. Error mapping exposes a closed set of safe admission/storage/profile categories and the projection exception's existing Error; raw exception text is never used for new library/delete failures. The pre-existing unexpected-error branches in game handlers and global middleware remain outside the approved rewrite scope; expected new typed failures are handled inside the touched routes.

Production registration was resolved (empty providers and identity-equal coordinator/hosted instance) without StartAsync or production reads. Successful route behavior was exercised only in the temporary fixture. The task does not certify vendor support, credential handling, real game launch, native AppData scans, or a working online connector. No launch-policy/UI/provider work, new dependencies, global Git configuration, push, merge, or release was performed. Independent review is controller-owned and remains the controller's next step.

The first staged diff check found a newly authored blank line at the report's EOF (exit 2); removed that line. Final working-tree and staged diff checks are recorded in the handoff after the corrected report is staged. Commit uses command-local Codex author identity. The commit SHA is supplied in the implementer handoff.
