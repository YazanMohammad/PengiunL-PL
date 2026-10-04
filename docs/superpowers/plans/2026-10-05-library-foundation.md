# Account Library Foundation Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Separate account-library membership from machine installations and launch preferences, retain durable offline snapshots, and provide safe coordination for separately delivered online connectors.

**Architecture:** Add a focused library subsystem with immutable records, an atomic snapshot store, passive account reads, local discovery, projection, and lifecycle-owned sync. Adapt existing game/launch endpoints and React components to the same membership rules; keep vendor integrations and launcher process mechanics intact.

**Tech Stack:** Existing .NET 10/C#/ASP.NET Core, System.Text.Json, xUnit/TestHost, React 18/TypeScript/Vite, and Vitest/Testing Library. Use framework `TimeProvider` and immutable collections; no new production dependency is planned.

**Spec:** `docs/superpowers/specs/2026-10-05-library-foundation-design.md` at `a4afade`, approved in chat after its written-spec handoff. This plan is awaiting review; implementation has not started.

## Global Constraints

- Worktree: `C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation`; branch: `feature/library-foundation`; source baseline: `c0c2de3`.
- Only the foundation is included. Ship no production online provider, sign-in flow, vendor credential input, fake working connector, automatic merge, push, or release.
- Membership evidence kinds: `AuthenticatedLibrary`, `LocalLibraryCache`, and `Inferred`. All existing scanner/migrated associations are `Inferred` and never counted as owners.
- Installation states: `Installed`, `NotInstalled`, and `Unknown`; `isInstalled` is true only for `Installed`. Unknown is neither Installed nor Ready to install.
- Keep existing public game IDs where identity is established, existing game-array responses, dark UI, search, view modes, sorting, pagination, and launcher protocols.
- Product IDs are opaque and case-sensitive unless a later provider explicitly canonicalizes them. Never merge by display name or across platforms.
- Persist `%APPDATA%/PenguinLauncher/library/library-v1.json`; internal fixed paths, injected test root, no secrets/raw vendor responses, and no projected-games writes to legacy `state.json`.
- Migration must leave legacy accounts/preferences/session backups/metadata caches untouched; legacy installation flags require revalidation.
- At most one sync per binding and two concurrently executing bindings; complete snapshots only, with subject and generation checks at commit.
- Two-minute overall sync deadline, maximum 30-second provider call, at most two transient retries, Retry-After within the overall deadline.
- Maximum 100,000 staged products per binding and 10 MiB parsed data per provider call; excess fails rather than truncating.
- Retain only the newest 100 finished operations in memory. Restart/eviction invalidates operation IDs, not persisted health or cached games.
- Reads/rescan/scan-only must not authenticate, capture sessions, stop processes, swap accounts, or implicitly sync.
- Strict TDD for behavioral changes; fresh implementer and independent reviewer per task; fix/re-review all important findings before advancing. Cases already correctly implemented are passing characterization, not fabricated RED; never break correct code to manufacture failure.
- Unexpected behavior/test failures invoke systematic-debugging before any fix. No unrelated formatting or dependency remediation.
- Every major task runs the full verification matrix. Preserve baseline failures as baseline failures, never misattribute or hide them.
- Tests use synthetic providers/games/accounts, temporary directories, and injected process boundaries. No personal vendor/session data or real game launch.

## Review Focus

- Provider IDs differing only by case or titles shared across storefronts must not merge; pin in Task 1.
- A corrupt/truncated legacy account file is a read failure, not proof that every account was deleted; pin in Task 3 and Task 5 commit tests.
- An unplugged drive or Windows access-denied path must show unknown/stale installation, not an Install button; pin in Tasks 4 and 8.
- Disconnect/deletion/reconnect after the last page but before disk replacement must invalidate the old sync; pin in Tasks 5 and 6.
- React StrictMode, unmount, and a late response from the previous local API session must not leave polling alive or replace the current library; pin in Task 8.

---

## File map and dependency order

Full `src/` and `tests/` paths below are relative to the worktree root. In
Tasks 1-7, source paths beginning `Models/`, `Services/`, or `Endpoints/` are
under `src/PenguinLauncher/`; abbreviated test/fixture file names are siblings
of that task's first full test path (Fixtures always means the existing
`tests/PenguinLauncher.Tests/Fixtures/` directory). Task 8 source/test paths
are relative to `src/penguinlauncher-ui/` unless already prefixed with it.
Types within one file belong together; do not split every record into its own
file or extract unrelated
scanner/UI code. Order is 1 -> 2 -> 3 -> 4 -> 5 -> 6 -> 7 -> 8 -> 9.

| Task | Created files and responsibility | Existing files touched |
| --- | --- | --- |
| 1 | `src/PenguinLauncher/Models/Library/LibraryModels.cs`, `LibraryApiModels.cs`; `Services/Library/LibraryProjectionService.cs`: facts and pure projection | `Models/Game.cs`; `tests/PenguinLauncher.Tests/Models/JsonContractTests.cs` |
| 2 | `Services/Library/ILibrarySnapshotStore.cs`, `LibrarySnapshotStore.cs`, `LibraryFileSystem.cs`: transactions/recovery | None |
| 3 | `Services/Library/LegacyStateReader.cs`, `StoredAccountCatalog.cs`, `LibraryMigration.cs`: passive reads/idempotent migration | `Services/Storage/JsonStorageService.cs`: injectable test root only |
| 4 | `Services/Library/LocalLibraryDiscovery.cs`, `InstallationProbe.cs`, `LibraryServiceRegistration.cs`: local observations and foundational DI | `Program.cs`, `Services/GameScanner/GameScannerService.cs`, `IGameScanner.cs`; individual scanners only if needed to report completeness |
| 5 | `Services/Library/ILibraryProvider.cs`, `LibrarySyncCoordinator.cs`, `LibrarySyncPolicy.cs`: paged sync/lifecycle/limits | None |
| 6 | `Endpoints/LibraryEndpoints.cs`: real HTTP wiring | `Services/Library/LibraryServiceRegistration.cs`, `Program.cs`, `Endpoints/GameEndpoints.cs`, `Endpoints/AccountEndpoints.cs` |
| 7 | `Services/Library/LibraryLaunchPolicy.cs`: pure selection; `Services/LaunchManager/ILaunchEffects.cs`: test boundary | `Services/LaunchManager/LaunchManagerService.cs` |
| 8 | `src/penguinlauncher-ui/src/hooks/useLibrarySync.ts`, `components/LibrarySyncStatus.tsx`, `lib/library.ts`: lifecycle/status/shared membership presentation | Existing types/client/session-aware hook/library/cards/list/details/sidebar and corresponding tests |
| 9 | `docs/superpowers/reports/2026-10-05-library-foundation.md` plus evidence files | `README.md`, `docs/superpowers/roadmap-status.md`, generated `wwwroot` only from verified UI build |

Each task lists its exact tests. Reuse `TemporaryDirectory` and existing API
boundary/session fixtures; do not pretend synthetic route-only fixtures verify
production endpoint registrations.

## Shared data contract (Task 1 owns these definitions)

In `Models/Library/LibraryModels.cs`, use records and `ImmutableArray<T>`; all
timestamps are `DateTimeOffset` UTC. Define these constructor fields exactly:

```csharp
GameKey(Platform Platform, string ProductId)
LibraryGame(GameKey Key, string PublicId, string Name, string? CoverImageUrl,
    string? BackgroundImageUrl, string? LaunchUri, bool InstallActionValidated)
LibraryBinding(string Id, string AppAccountId, Platform Platform,
    string ProviderId, string Subject, long Generation, BindingState State)
InstallationObservation(GameKey Key, string InstallPath,
    InstallationStatus Status, DateTimeOffset ObservedAt, bool IsStale)
LibraryMembership(GameKey Key, string AppAccountId, string? BindingId,
    string? Subject, MembershipEvidence Evidence, DateTimeOffset ObservedAt,
    string SourceRevision)
LibraryHealth(string BindingId, string? ActiveOperationId,
    DateTimeOffset? LastAttemptAt, DateTimeOffset? LastSuccessAt,
    string? LastFailureCode)
LibraryDocument(int SchemaVersion, long Revision, bool LegacyMigrationComplete,
    ImmutableArray<LibraryGame> Games,
    ImmutableArray<InstallationObservation> Installations,
    ImmutableArray<LibraryMembership> Memberships,
    ImmutableArray<LibraryBinding> Bindings,
    ImmutableArray<LibraryHealth> Health)
```

Enums: `InstallationStatus` and `MembershipEvidence` use the Global Constraints
values; `BindingState` is `Connected`, `Disconnected`, `LocalOnly`.
`LibraryDocument.Empty` has schema 1, revision 0, migration false, empty arrays.
`LocalOnly` is reserved for a future validated local-cache binding, not legacy
history; no current scanner creates it. Bindings have nonempty subject/provider
IDs; generations and revisions are nonnegative. Duplicate game keys within
Games, duplicate installation keys, duplicate binding IDs, duplicate membership
(game key, account, evidence) tuples, and membership/binding subject/platform
mismatches are invalid. Public IDs must be nonempty and unique across different
game keys; conflicting identities fail safely rather than silently overwriting
a card or launch target. Multiple owners for one game key are valid memberships.

`Inferred` records have null binding/subject and are never eligible; eligible
records require a matching binding and an existing same-platform app account.
Disconnected membership stays displayable, but is never an automatic swap
candidate. Projection does not promote evidence or modify its inputs.

In `Models/Library/LibraryApiModels.cs`, define:

```csharp
GameMembershipInfo(string AccountId, MembershipEvidence Evidence,
    DateTimeOffset ObservedAt, bool IsStale, bool CanAutoSelect)
LibraryProviderCapabilities(string ProviderId, Platform Platform, bool SupportsSync)
LibraryAccountStatus(string AccountId, string Source, bool CanSync,
    DateTimeOffset? LastAttemptAt, DateTimeOffset? LastSuccessAt, string? FailureCode)
LibraryStatus(ImmutableArray<LibraryProviderCapabilities> Providers,
    ImmutableArray<LibraryAccountStatus> Accounts, string? WarningCode)
LibraryOperation(string Id, string AccountId, string State,
    DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? FailureCode)
LibraryError(string Code, string Message)
```

Sources: `local_only`, `cached`, `syncing`, `refresh_failed`, `disconnected`,
`provider_unavailable`. Operation states: `pending`, `running`, `succeeded`,
`failed`, `cancelled`. Use typed constants for these strings.
Add `InstallationStatus`, `ImmutableArray<GameMembershipInfo> Memberships`,
`bool CanPlay`, `bool CanInstall` as init properties on existing `Game`; do not
remove its current constructor/fields. Projection fills these properties;
legacy constructors initialize status consistently with their `IsInstalled`
parameter, and use empty memberships. Web JSON stays camelCase with enum strings.
`CanPlay` requires a known Installed observation and an existing launch URI or
install path; `CanInstall` requires NotInstalled, eligible membership, a nonempty
URI, and InstallActionValidated. Unknown allows neither action in this foundation.
Freshness is explicit: persisted membership is cached; mark IsStale if its binding
is disconnected or the last attempt failed/interrupted. Do not invent a fresh
online check merely because the app restarted.

## Execution and evidence protocol

After plan approval only, prepare existing dependency versions in the isolated
worktree (`dotnet restore PenguinLauncher.sln`; UI `npm ci --ignore-scripts`)
and run baseline checks before Task 1. Do not run the real app/scan-only as a
test against personal profiles. Store exact commands, exits, counts, and baseline
failures under `docs/superpowers/reports/library-foundation/`.

Per task: fresh implementer reads this plan/spec and its prerequisites; writes
tests; records RED; minimal implementation; focused GREEN; full matrix; independent
review against spec and task; same implementer fixes findings with regression
tests; independent re-review. Commit only focused files with fresh verification.
Reviewers must inspect actual diff and evidence, not only implementer summaries.

Full matrix (root unless stated otherwise):

```powershell
dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal
# UI working directory: src/penguinlauncher-ui
npm test -- --reporter=dot
npm run typecheck
npm run build
# Worktree root again
dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal
dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal
git diff --check
```

No configured ESLint/E2E command exists. Record formatter baseline diagnostics;
do not fix unrelated whitespace. The previously observed 165 formatter failures
and nine npm advisories are historical evidence, not this worktree's fresh
baseline. UI build writes tracked `wwwroot`; defer changed production bundles
to Task 8/9. If earlier checks introduce newline-only drift, inspect it and use
`apply_patch` to restore only proven generated drift, preserving other changes.
Use command-local Git author identity if none is configured; no global changes.

### Task 1: Immutable library facts and ownership projection

**Files:** Create the three Task 1 production files in the map and
`tests/PenguinLauncher.Tests/Library/LibraryProjectionTests.cs`; modify `Game.cs`
and `Models/JsonContractTests.cs`.

**Interfaces:** Produces
`ImmutableArray<Game> LibraryProjectionService.Project(LibraryDocument document, ImmutableArray<Account> accounts)`.
Consumes shared records above and existing `Account`; launch mappings are not
an input. Eligible membership uses exact binding/subject/game-key checks;
app account comparisons retain existing case-insensitive ID semantics.

- [ ] **Write `InferredHintsDoNotBecomeOwners` and DTO regressions.** Arrange an
  installed game with inferred hints for accounts A/B; assert
  `Assert.Empty(projected.Single().AssociatedAccountIds)` and
  `Assert.Empty(projected.Single().Memberships)`; assert legacy JSON fields
  remain and `installationStatus` is `Installed`.
- [ ] **Run RED.** `dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibraryProjectionTests --verbosity minimal`.
  New contract tests initially fail to compile because the named library types
  do not exist; record this honestly as contract RED, not a behavioral bug proof.
- [ ] **Implement records and pure projection.** One card per exact `GameKey`;
  memberships only for matching existing platform profiles/bindings. Preserve
  public IDs and deterministic metadata; initialize additive DTO properties.
- [ ] **Write and run RED for projection edge cases before handling them.**
  `OpaqueProductIdCaseIsDistinct`: `Assert.Equal(2, games.Length)` for `Ab`/`ab`;
  `SameTitleAcrossPlatformsIsDistinct`: count 2;
  `TwoOwnersProduceOneCard`: `Assert.Equal(new[] { "a", "b" }, owners.Order())`;
  `DisconnectedOwnerCannotAutoSelect`: membership visible, `CanAutoSelect == false`;
  `MissingOrWrongPlatformAccountExcluded`: empty owners;
`ConflictingPublicIdsAreRejected`: safe `invalid_identity` rather than collapse;
  `UnknownInstallationIsNotReady`: false `IsInstalled`, `CanPlay`, `CanInstall`;
  `RemovingMembershipKeepsInstallation`: installed card with empty owners.
- [ ] **Implement only the newly pinned cases and run focused GREEN.** Use the
  combined filter `--filter "FullyQualifiedName~LibraryProjectionTests|FullyQualifiedName~JsonContractTests"`; all pass.
- [ ] **Run the full matrix and independent review/fix/re-review.** Check
  record immutability, input arrays unchanged, and JSON compatibility specifically.
- [ ] **Commit focused deliverable.** `feat: model library evidence and project account ownership`.

### Task 2: Atomic snapshot transactions and recovery

**Files:** Create the three Task 2 store files and
`tests/PenguinLauncher.Tests/Library/LibrarySnapshotStoreTests.cs`,
`Fixtures/FaultingLibraryFileSystem.cs`, `Fixtures/ManualLibraryTimeProvider.cs`.
The manual time provider is a test-only TimeProvider subclass with
`void Advance(TimeSpan amount)` and deterministic timers; Task 5 reuses it.

**Interfaces:** Define in `ILibrarySnapshotStore.cs`:

```csharp
LibraryStoreRead(LibraryDocument Document, string? WarningCode)
Task<LibraryStoreRead> ReadAsync(CancellationToken cancellationToken)
Task<LibraryStoreRead> UpdateAsync(
    Func<LibraryDocument, CancellationToken, ValueTask<LibraryDocument>> update,
    CancellationToken cancellationToken)
```

Both methods belong to `ILibrarySnapshotStore`; `LibrarySnapshotStore` implements
it. Constructor inputs: absolute root, `ILibraryFileSystem`, `TimeProvider`.
`LibraryStoreException` exposes `Code`, never a user-visible raw I/O message.
`ILibraryFileSystem` lives in `LibraryFileSystem.cs`: async read bytes, acquire
exclusive lock (`IAsyncDisposable`), write+flush a fresh staging file, atomic
commit preserving backup, and delete only the owned staging file. Method names:
`ReadAsync`, `AcquireLockAsync`, `WriteStagedAsync`, `CommitAsync`, `DeleteStaged`.
Exact signatures (all instance methods):

```csharp
Task<byte[]?> ReadAsync(string path, CancellationToken ct)
Task<IAsyncDisposable> AcquireLockAsync(string path, TimeSpan timeout, CancellationToken ct)
Task<string> WriteStagedAsync(string root, ReadOnlyMemory<byte> data, CancellationToken ct)
Task CommitAsync(string stagedPath, string primaryPath, string backupPath,
    bool primaryIsValid, CancellationToken ct)
void DeleteStaged(string stagedPath)
```

File names: primary `library-v1.json`, backup `library-v1.backup.json`, lock
`library-v1.lock`; staging GUID names in the same root. Lock timeout: five seconds.
Use `FileShare.None` and flushed staging bytes; `File.Replace` when primary exists,
same-volume move for first commit. For a recovered corrupt primary, atomically
overwrite it with valid staged data without replacing the last-valid backup with
corrupt bytes. Readers also participate in the lock protocol. Check cancellation
before atomic replacement; once it succeeds, report the durable result rather
than cancellation of a write that has already committed.

- [ ] **Write `FailedReplacePreservesCommittedSnapshot`.** Seed revision 1;
  inject replace failure; assert update throws safe code `storage_write_failed`,
  re-read revision 1, primary bytes unchanged, no in-memory revision 2 published.
- [ ] **Run RED.** `dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibrarySnapshotStoreTests --verbosity minimal`.
- [ ] **Implement the transaction and filesystem boundary.** Re-read latest
  document under both locks, validate, increment revision exactly once, serialize
  UTF-8 JSON, stage/flush/replace, and return a detached immutable result.
  If the callback returns its unchanged input object, skip write/revision change;
  callers cannot assign document revisions or downgrade schema. This no-op rule
  supports repeat migration and idempotent disconnect.
- [ ] **Write and run RED for recovery and contention.**
  `TwoStoreInstancesKeepBothAccountUpdates`: two concurrent commits survive;
  `CorruptPrimaryRecoversLastValidBackup`: correct revision and `recovered_backup`;
  `BothFilesCorruptAreUntouched`: read/update fail `storage_corrupt`, hashes equal;
  `NewerSchemaCannotBeOverwritten`: `schema_unsupported`, primary unchanged;
  `FlushFailureNeverCommits`: old revision persists;
  `LockDeadlineIsBounded`: `storage_busy` at five seconds using fake clock;
  `AbandonedStagingIsNotImported`: ignored staged contents;
  `InvalidBindingsAreRejected`: malformed/duplicate/mismatched records fail.
- [ ] **Implement each pinned case and run focused GREEN.** Preserve a valid
  recovered backup when the next write repairs the primary. Validate primary
  newer-schema status before considering any older backup.
- [ ] **Run full matrix and independent review/fix/re-review.** Include real
  temporary-filesystem two-instance tests, cancellation, and store disposal.
- [ ] **Commit.** `feat: persist library snapshots with atomic recovery`.

### Task 3: Passive profile reads and reversible legacy migration

**Files:** Create the three Task 3 files and
`tests/PenguinLauncher.Tests/Library/LibraryMigrationTests.cs`,
`StoredAccountCatalogTests.cs`, `Fixtures/LibraryTestData.cs`; modify
`Services/Storage/JsonStorageService.cs` only for an optional injected root.

**Interfaces:** `LegacyStateReader` implements `ILegacyStateReader`, defined in
the same file: `Task<AppState> ReadAsync(CancellationToken cancellationToken)`;
constructor accepts the absolute legacy state-file path, reads detached JSON,
and never saves/discovers profiles. Missing file returns a new empty state;
malformed/inaccessible file throws `LegacyStateReadException` with safe code.
`IStoredAccountCatalog` in `StoredAccountCatalog.cs` produces
`Task<ImmutableArray<Account>> ReadAsync(CancellationToken cancellationToken)`.
`Task LibraryMigration.EnsureAsync(CancellationToken cancellationToken)` consumes
reader/store and commits migration once; historical installs initially Unknown.
`LibraryTestData` provides reusable synthetic document/account fixtures only.
Add `JsonStorageService(string? appDataDirectory = null)` so fixtures can seed
legacy state safely. The default remains the existing AppData/PenguinLauncher;
make path fields instance fields, retain current Load/Save behavior/signatures,
and do not implement general storage transactions in this seam.

- [ ] **Write `MigrationNeverPromotesLegacyOwnersOrWritesLegacyState`.** Use
  temporary legacy JSON with games, A/B hints, and mappings; assert inferred
  memberships only, `LegacyMigrationComplete == true`, legacy bytes unchanged,
  zero eligible owners, and no external session files touched.
- [ ] **Run RED.** `dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~LibraryMigrationTests|FullyQualifiedName~StoredAccountCatalogTests" --verbosity minimal`.
- [ ] **Implement migration/catalog.** Keep existing public IDs. For now use
  `GameKey(platform, "legacy:" + publicId)` except numeric Steam app IDs and
  Riot's explicit known product IDs, whose existing stable keys are preserved;
  Epic/EA/name-derived IDs are never presumed canonical. No title-only matching.
  Retain inferred associations as hints; do not create online bindings.
- [ ] **Add and characterize the legacy-store test-root seam.**
  `InjectedLegacyRootWritesOnlyTemporaryDirectory`: seed using SaveAsync and
  re-read within TemporaryDirectory; assert the injected state file exists and
  default paths were never opened by the fixture. This is test isolation,
  not red evidence for the ownership fix. Reviewer checks unchanged default
  path and unchanged JSON format.
- [ ] **Write and run RED for idempotence/passive reads.**
  `SecondMigrationDoesNotReimportChangedLegacyHints`: revision unchanged;
  `FailedMigrationDoesNotMarkComplete`: next valid attempt can retry;
  `MalformedAccountFileIsReadFailureNotDeletion`: exception, no empty success;
  `ProfilesAreDetachedAndDoNotInvokeSwappers`: replacing an item via immutable
  SetItem cannot affect a subsequent read, rejecting swapper call count 0;
  `UnknownIdStaysSeparate`: same names never merge;
  `OldWriterCannotOverwriteLibraryMembership`: legacy rewrite leaves new file
  byte-identical and snapshot intact.
- [ ] **Implement pinned cases and run focused GREEN.** Do not add legacy-store
  global transaction changes or session migration.
- [ ] **Run full matrix and independent review/fix/re-review.** Inspect migration
  path containment and source-file byte preservation.
- [ ] **Commit.** `feat: migrate library hints through passive profile reads`.

### Task 4: Local discovery without invented ownership or destructive refresh

**Files:** Create Task 4 files and
`tests/PenguinLauncher.Tests/Library/LocalLibraryDiscoveryTests.cs`,
`GameScannerServiceTests.cs`; modify existing scanner service/interface and
individual scanner files only for explicit outcome information when required.

**Interfaces:** `IInstallationProbe` (in `InstallationProbe.cs`) returns
`Task<InstallationStatus> CheckAsync(string path, CancellationToken cancellationToken)`.
Production probe distinguishes known absence from inaccessible/unready roots;
do not use `Directory.Exists == false` as proof of uninstallation.
`LocalScanOutcome(Platform Platform, string State, ImmutableArray<Game> Games,
ImmutableArray<string> CoveredRoots)` uses complete/partial/unavailable/error
constants; add optional `Task<LocalScanOutcome> IOutcomeGameScanner.ScanOutcomeAsync(CancellationToken ct)`
alongside unchanged `IGameScanner`, not a blanket rewrite of implementations.
Legacy adapters report partial positive evidence, never successful completeness.
`Task<ImmutableArray<Game>> LocalLibraryDiscovery.RefreshAsync(CancellationToken ct)` returns projected games;
`GameScannerService.ScanAllAsync()` and `GetGamesAsync(bool forceRescan = false)`
retain signatures but delegate to discovery/store/migration/projection/catalog.

- [ ] **Write existing-service bug regressions first.**
  `ScanDoesNotAssignAllPlatformAccounts`: fake Epic game plus A/B profiles,
  returned owners empty;
  `ScanMappingDoesNotProveOwnership`: mapped A still absent from owners;
  `ScanDoesNotCallAccountSwapperDiscovery`: rejecting swapper calls zero;
  `FailedLocalScanRetainsOnlineLibrary`: complete prior membership still visible.
- [ ] **Run behavioral RED before replacing the service.**
  `dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~GameScannerServiceTests --verbosity minimal`.
  Arrange the current service with Task 3's injected-root JsonStorageService,
  synthetic profiles/fake scanners, and a recording fake IAccountSwapper. Do not
  construct real vendor swappers or point tests at live AppData.
  New retained-online-library tests may first require the new dependency
  signature; distinguish those contract failures from the old fallback behavior
  failures. Preserve old-safe fixture construction until its RED is recorded.
- [ ] **Implement discovery delegation without legacy writes.** Probe current
  paths, merge observed metadata using Task 3 identity rules, store installation
  facts/hints only, and return projection. Run migration before first read.
  A passive GET does not run a scan or metadata/network refresh; explicit scan does.
- [ ] **Wire the foundation when changing scanner constructor dependencies.**
  Create `IServiceCollection LibraryServiceRegistration.AddLibraryServices(IServiceCollection services)`
  with production fixed roots/projection/migration/catalog/store/probe/discovery,
  call it from Program, and retain GameScannerService registration. Do not defer
  required DI until Task 6; the app must remain constructible after this task.
  Add `ScannerDependenciesResolveWithoutVendorCalls` using real registrations
  with synthetic path overrides in the test service collection, assert the
  scanner resolves and no vendor/provider method is invoked during construction.
- [ ] **Write and run RED for scan outcomes.**
  `UnavailableDriveBecomesUnknown`: false IsInstalled, retained game/membership;
  `AccessDeniedIsNotAbsence`: Unknown;
  `SuccessfulAbsenceRemovesInstallNotMembership`: NotInstalled with same owner;
  `PartialEmptyScanDoesNotClearOtherLocations`: retained observations;
  `CompleteCoveredRootOnlyChangesThatRoot`: unaffected other-drive games;
  `SkippedLauncherDoesNotEraseAccountLibrary`: cache remains;
  `ScanOnlyNeverSyncsOrCaptures`: provider/swapper call counts zero.
- [ ] **Implement pinned cases and run focused GREEN.**
  `dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~LocalLibraryDiscoveryTests|FullyQualifiedName~GameScannerServiceTests" --verbosity minimal`.
  Honor CancellationToken in new work. Existing scanner internals remain unless
  narrow outcome reporting is necessary; do not trust their swallowed errors.
- [ ] **Run full matrix and independent review/fix/re-review.** Explicitly check
  no writes to AppState.Games and no incidental account capture during reads.
- [ ] **Commit.** `fix: separate local installs from account library membership`.

### Task 5: Bounded, account-scoped sync coordinator

**Files:** Create Task 5 files and
`tests/PenguinLauncher.Tests/Library/LibrarySyncCoordinatorTests.cs`,
`LibrarySyncLifecycleTests.cs`, `Fixtures/ScriptedLibraryProvider.cs`,
reuse `Fixtures/ManualLibraryTimeProvider.cs` from Task 2.

**Interfaces:** In `ILibraryProvider.cs` define
`LibraryProviderCapabilities Capabilities { get; }` and
`Task<LibraryPage> ReadPageAsync(LibraryBinding binding, string? cursor, CancellationToken cancellationToken)`.
`LibraryPage(string AuthenticatedSubject, ImmutableArray<LibraryGame> Products,
string? NextCursor, bool IsComplete, string SourceRevision, long ParsedBytes)`;
IsComplete true is valid only for a terminal page, not an intermediate cursor.
Providers must supply measured parsed-byte size; test boundary sizes explicitly.
`LibraryProviderException` carries safe code, `bool IsTransient`, and optional
`TimeSpan RetryAfter`, never raw response. This file defines contracts only.

Coordinator consumes store/catalog/providers/TimeProvider, implements `IHostedService`
and `IAsyncDisposable`, and produces:
`Task<LibraryOperation> StartSyncAsync(string accountId, CancellationToken ct)`,
`LibraryOperation? GetOperation(string operationId)`,
`Task DisconnectAsync(string accountId, CancellationToken ct)`,
`Task<LibraryStatus> GetStatusAsync(CancellationToken ct)`.
Use a typed `LibraryOperationException(Code)` for expected rejection. Disconnect
is also the account-deletion invalidation hook. No Connect endpoint is created.

- [ ] **Write `PartialSecondPageCannotReplaceLastGoodSnapshot`.** Seed game X;
  provider returns Y then fails; assert persisted owners still X, final operation
  failed, LastSuccessAt unchanged, safe failure code, no published partial Y.
- [ ] **Run RED.** `dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibrarySyncCoordinatorTests --verbosity minimal`.
- [ ] **Implement staging/commit core and policy constants.** Register operation
  ownership before starting background work; observe all task failures. Validate
  page identity/records/revisions/cursor progress; commit only complete terminal
  snapshot. Check account existence and binding generation inside store update.
- [ ] **Write and run RED for pagination/limits/retry cases.**
  `CompleteTwoPagesCommitBothGames`, `CompleteEmptyLibraryRemovesOnlyItsOwner`,
  `SubjectMismatchFailsWithoutCommit`, `RepeatedCursorFails`,
  `ConflictingDuplicateProductFails`, `MalformedPageFails`,
  `AccountReadFailureDoesNotCommitOrDelete`,
  `Product100001AndPage10485761FailWithoutTruncation`,
  `RetryAfterHonoredWithinTwoMinuteBudget`, `ThirdTransientFailureStops`,
  `ThirtySecondCallDeadlineCancels`, `AuthenticationFailureDoesNotRetry`.
  Assert unchanged prior membership for every failure; advance fake time, no sleeps.
- [ ] **Implement pinned cases and run focused GREEN.** Use two retries after
  the first call, 250ms then 500ms delay when no Retry-After is supplied, capped by
  remaining deadline. A page at exactly 10,485,760 bytes is allowed.
- [ ] **Write and run lifecycle RED before implementing races.**
  `SameBindingReturnsSameOperationId`: parallel callers get one provider fetch;
  `OnlyTwoProvidersRunConcurrently`: third operation pending;
  `DifferentAccountCommitsDoNotClobber`: both snapshots survive;
  `DisconnectAfterLastPageBeforeCommitWins`: old generation never publishes;
  `ReconnectGenerationRejectsLateResult`: even same subject cannot revive old work;
  `DeletedProfileCannotCommit`: no repopulation;
  `DisconnectKeepsCachedGames`: disconnected status, no CanAutoSelect;
  `RestartMarksInterruptedWithoutProviderCalls`: cache intact;
  `Finished101EvictsOldest`: old operation missing, persisted health intact;
  `ShutdownCancelsAndObservesAllWork`: no surviving workers or unobserved error.
- [ ] **Implement lifecycle cases and run both sync test classes GREEN.** Only
  coordinator shutdown/binding invalidation cancel shared work; cancelling one
  HTTP request stops that caller, not another caller's shared sync. Repeated
  disconnect is idempotent. Store generation change precedes cancellation.
  Race tests pause before entering the store's commit decision. Disconnect and
  sync serialize through the store transaction: if a sync already committed
  first, disconnect keeps that cached snapshot but disables subsequent work;
  no old-generation commit may occur after disconnect has durably invalidated it.
- [ ] **Run full matrix and independent review/fix/re-review.** Review disposal,
  lock ordering, deadlines, replacement failure, and serializable/no-secret data.
- [ ] **Commit.** `feat: coordinate complete account library snapshots safely`.

### Task 6: Production route wiring and account-deletion invalidation

**Files:** Create LibraryEndpoints and the following tests,
`tests/PenguinLauncher.Tests/Fixtures/LibraryApiFixture.cs`,
`Endpoints/LibraryEndpointsTests.cs`, `LibraryAccountDeletionTests.cs`;
modify Task 4's LibraryServiceRegistration plus Program/GameEndpoints/AccountEndpoints.

**Interfaces:** `IServiceCollection LibraryServiceRegistration.AddLibraryServices(IServiceCollection services)`
uses fixed AppData roots, production store/probe/catalog, and one singleton
coordinator registered also as hosted service. Register an empty production
`IEnumerable<ILibraryProvider>`; no test fake escapes into Program.
`LibraryEndpoints.MapLibraryEndpoints(WebApplication app)` maps the spec's exact
five endpoints. API data uses Task 1 DTOs; `/api/library/accounts` retains Account
fields but nulls SessionBackupPath, never exposes raw stored sessions.

- [ ] **Write real endpoint tests.** Fixture wires actual endpoint extension
methods, boundary, temporary storage, test catalog/provider, and rejecting vendor
swappers. No launch route/process is exercised in this fixture.
`MissingLocalTokenRejectsBeforeHandler`: 401, no provider/discovery calls;
`UnknownAccountIs404`; `NoProviderIs409`: code `provider_unavailable`;
`UnconnectedAccountIs409`: `connection_required`;
`SyncIs202WithReusableOperationId`; `UnknownOperationIs404`;
`StoredAccountsReadDoesNotCapture`: zero swapper calls, backup path null;
`ExistingGameEndpointsReturnArrayWithLegacyFields`.
- [ ] **Run RED.** `dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibraryEndpointsTests --verbosity minimal`.
- [ ] **Implement routes/registration.** POST disconnect of existing unbound
  account returns 200 idempotently, unknown account 404. New routes return
  `LibraryError` with fixed safe messages; never expose exception/body strings.
  Catch expected errors inside handlers so the older global exception middleware
  cannot leak new library failures. Wire MapLibraryEndpoints in Program.
  Map typed library/storage failures safely in the touched game handlers too;
  this does not authorize rewriting unrelated global/account exception contracts.
- [ ] **Write deletion/security RED.** `DeletionInvalidatesBeforeProfileRemoval`:
  block deletion, release final page, assert generation invalidated first;
  `FailedProfileDeletionKeepsSyncDisabled`: return failure, cache retained;
  `SyncErrorCannotExposeSecretCanary`: response excludes synthetic token/raw error;
  `RealGameReadDoesNotCallLegacyDiscoveryOrProvider`: both call counts zero;
  `ProductionRegistrationContainsNoOnlineProvider`: empty providers from real
  registration, not a hand-written test replacement.
- [ ] **Implement deletion hook and run focused GREEN.** Resolve profile
  passively, invalidate all its bindings before existing remove operation,
  preserve original deletion/session behavior otherwise. On failure, return a
  clear safe response that refresh remains disabled; do not silently reconnect.
- [ ] **Run full matrix and independent review/fix/re-review.** Test routes
  under the actual local API boundary and failure response cache controls.
- [ ] **Commit.** `feat: expose passive library status and account sync lifecycle`.

### Task 7: Launch targeting uses membership without session side effects in tests

**Files:** Create Task 7 files,
`tests/PenguinLauncher.Tests/Library/LibraryLaunchPolicyTests.cs`,
`LaunchManagerLibraryTests.cs`, `Fixtures/RecordingLaunchEffects.cs`;
modify LaunchManagerService and DI registration for its new boundary.

**Interfaces:** `LibraryLaunchPolicy.Resolve(Game game, ImmutableArray<Account> accounts,
string? requestedAccountId, string? preferredAccountId)` returns
`LibraryLaunchDecision(string? TargetAccountId, ImmutableArray<Account> Candidates,
string? FailureCode)` defined beside the policy. `Candidates.Length > 1` means
conflict; null target/no error for unverified installed current-session launch.
`ILaunchEffects` mirrors only current effects used by this workflow:
`Task<Account?> GetActiveAccountAsync(Platform platform, CancellationToken ct)`,
`Task<bool> SwapAsync(Platform platform, Account account, CancellationToken ct)`,
`Task DelayAfterSwapAsync(CancellationToken ct)`, and
`Task<bool> LaunchAsync(Game game, CancellationToken ct)`.
Production adapter delegates to current swappers/process helpers/2500ms delay;
no command/URI or process-selection redesign. Define production `LaunchEffects`
in `ILaunchEffects.cs`; move only current launch-effect helper routines needed
by that adapter, preserving selection order/protocol behavior. Tests only record.

- [ ] **Introduce and characterize the effects seam before bug regressions.**
  Mechanically delegate current active lookup/swap/delay/process effects without
  changing policy; `ExistingEffectsOrderIsPreserved` asserts the same call order
  using the recording adapter. This safety prerequisite is not ownership RED.
  No test may exercise the old code's real ProcessHelper branch.

- [ ] **Write existing launch regressions first.** `MappedAccountIsNotAnOwner`:
  installed unknown game retains explicit preference but no fabricated conflict;
  `CrossPlatformExplicitTargetNeverSwaps`: failure, effects calls zero;
  `DisconnectedSingleOwnerDoesNotAutoSwap`: target null;
  `VerifiedEntryRejectsNonMemberPreference`: failure before effects;
  `LaunchReadsProjectionNotLegacyGames`: projected game lookup succeeds despite
  stale/missing AppState.Games.
- [ ] **Run RED.** `dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LaunchManagerLibraryTests --verbosity minimal`.
  Use the new effects seam for safety, never invoke production swappers in tests.
- [ ] **Implement pure policy and lookup integration.** Preserve public
  LaunchGameAsync/CheckForConflictAsync signatures and LaunchResult/ConflictInfo
  response shapes. Resolve accounts from passive catalog; only explicit launch
  effects may ask the swapper for active session/swap.
- [ ] **Write and run additional RED cases.** `TwoConnectedOwnersPrompt`:
  exactly the two members returned; `DeletedAccountCannotBeTargeted`: failure;
  `UnknownInstallCannotInferInstall`: no effects;
  `UninstalledWithoutValidatedActionIsUnavailable`: no effects;
  `InstalledCurrentSessionStillLaunches`: one launch, no swap;
  `ExistingKnownTargetSwapThenLaunchOrder`: active lookup, swap, original delay,
  launch once; `FailedSwapDoesNotLaunch`: no launch after failure.
- [ ] **Implement action guards and run focused GREEN.** Include pure-policy
  tests with `--filter "FullyQualifiedName~LibraryLaunchPolicyTests|FullyQualifiedName~LaunchManagerLibraryTests"`.
  Do not label a successful process-start request as verified game startup.
- [ ] **Run full matrix and independent review/fix/re-review.** Confirm no
  other platform's sessions are affected and no launch effects occur on rejection.
- [ ] **Commit.** `fix: select launch accounts from library membership evidence`.

### Task 8: React library ownership, honest status, and safe refresh lifecycle

**Files:** Create Task 8 files and
`src/penguinlauncher-ui/tests/hooks/useLibrarySync.test.tsx`,
`tests/components/LibrarySyncStatus.test.tsx`, `tests/lib/library.test.ts`;
modify `src/types/index.ts`, `src/api/client.ts`, `src/hooks/useGames.ts`,
`src/components/GameLibrary.tsx`, `GameCard.tsx`, `GameListItem.tsx`,
`GameDetailsModal.tsx`, `Sidebar.tsx`, and their existing component/client tests.

**Interfaces:** Types mirror Task 1 API DTO camelCase exactly. New required Game
fields: `installationStatus`, `memberships`, `canPlay`, `canInstall`; update all
synthetic test builders, never default missing evidence to owned. Client produces
`getLibraryAccounts()`, `getLibraryStatus()`, `syncLibrary(accountId)`,
`getLibraryOperation(operationId)`, `disconnectLibrary(accountId)` with typed
responses and `encodeURIComponent` for path IDs; use existing authenticated request.
Allow request `AbortSignal`; preserve local session-generation assertions.

`useLibrarySync(accountId: string | null, onCommitted: () => Promise<void>)`
returns `{ status, operation, busy, error, sync, disconnect, refreshStatus }`;
poll active operation every 1000ms without overlaps, only after explicit sync.
`LibrarySyncStatus` consumes that state; no sign-in button is added.
In `lib/library.ts`: `ownsGame(game: Game, accountId: string): boolean`,
`getInstallationLabel(game: Game): string`, `canAutomaticallySelect(game: Game,
accountId: string): boolean`; membership, never platform fallback, is authoritative.

- [ ] **Write behavioral RED against current components.**
  `UnknownOwnerNotCountedForSamePlatformAccount`: count 0, account view empty;
  `GridAndListDoNotDisplayInventedOwner`: no Shared/Swaps-to fallback;
  `UnknownInstallHasNoInstallAction`: Unknown status, no enabled Install;
  `LaunchMappingShownAsPreferenceNotMembership`: no ownership badge;
  `DisconnectedCachedOwnerDoesNotAdvertiseAutoSwap`: no Switch & Play label.
- [ ] **Run RED.** UI:
  `npm test -- tests/components/GameLibrary.test.tsx tests/components/LibraryControls.test.tsx --reporter=dot`.
  Additive test types may need contract fixtures first; record behavior failures,
  not only TypeScript errors, for the existing fallback bug.
- [ ] **Implement shared membership/status helpers and component integration.**
  Account filters/counts/actions agree with backend; details and card/list share
  these helpers. Unknown excluded from installed/uninstalled filters, visible in
  All. Preserve layout/pagination/filter/search accessibility. `useGames` uses
  passive library accounts and retains current games on refresh errors.
- [ ] **Write sync-hook RED and client contract tests.**
  `FailedRefreshKeepsRenderedLibrary`: cached titles remain, visible alert;
  `ProviderUnavailableHasExplanationNotConnectButton`;
  `SyncPollsUntilSuccessThenRefreshesOnce`;
  `UnmountAbortsAndStopsPolling`: fake timers, no later requests;
  `AccountSwitchIgnoresOldCompletion`: previous promise cannot change new state;
  `ApiSessionRotationIgnoresOldResults`: no stale data/polling after invalidation;
  `StrictModeDoesNotDuplicateSync`: zero implicit POSTs, explicit sync once;
  `PathIdsAreEncoded`: slash/space in account ID never changes route;
  `AllLibraryNavigationRemainsUsable`: search/list/sort/load more still work.
- [ ] **Implement hook/status/client and run focused GREEN.**
  `npm test -- tests/hooks/useLibrarySync.test.tsx tests/components/LibrarySyncStatus.test.tsx tests/lib/library.test.ts tests/api/client.test.ts --reporter=dot`.
  Source labels: Local only - ownership unverified; Cached library; Syncing;
  Refresh failed - showing cached library; Disconnected - cached library;
  Online provider unavailable. Expose last-success time, safe accessible errors,
  disable controls when busy/unsupported/unconnected; no vendor tokens in browser.
- [ ] **Run full matrix and independent review/fix/re-review.** Inspect actual
  React UI with synthetic data at desktop/narrow widths, grid/list/details/status;
  preview-only fixtures stay outside production. Capture browser evidence and
  separately label native Photino verification unavailable unless actually run.
- [ ] **Commit focused source and freshly built matching bundle.**
  `feat: show account library evidence and offline sync status`.

### Task 9: Fresh whole-branch regression review and evidence handoff

**Files:** Update README and roadmap row 8a only with verified foundation status;
create main report and `docs/superpowers/reports/library-foundation/final-verification.md`,
`whole-branch-review.md`, and per-task evidence as execution progresses.

**Interfaces:** No new product interface. Consume completed task commits and
the approved spec's eight acceptance groups; do not mark connector projects or
the whole audit roadmap complete.

- [ ] **Run a fresh independent whole-project/whole-branch review.** Reviewer
  reads source, full diff from `c0c2de3`, plan/spec, tests, and evidence; actively
  checks regressions, migration loss, hidden ownership fallback, synchronization
  races, API compatibility, session side effects, and unsupported-provider claims.
- [ ] **For every important finding, add/observe a failing regression first.**
  Use systematic-debugging for unexpected failures, fix in focused commits,
  request independent re-review. Do not suppress tests to achieve green.
- [ ] **Verify spec coverage explicitly.** Record each acceptance group with
  exact tests and results; unresolved requirement is a gap, not completion.
  Confirm production providers empty, no secrets, no legacy projected-game writes,
  no unrelated roadmap changes, and no personal-data/vendor operations as tests.
- [ ] **Run the entire verification matrix again after the last fix.** Include
  fresh Release build and matching generated bundle; record exact commands/exits/
  counts. New failures block completion; established baseline diagnostics remain
  visible. If policy blocks a smoke check, disclose it and do not bypass the block.
- [ ] **Document actual outcome and remaining provider work.** README describes
  unknown ownership/status, intentional lower account counts, passive reads,
  offline retention, new cache/recovery, and no shipped sign-in connector. Report
  native/live-provider coverage separately; no full-support/security certification.
- [ ] **Run docs diff checks and verification-before-completion before commit.**
  Commit `docs: record library foundation verification and provider limits`.
- [ ] **Hand off the branch without merging/pushing/releasing.** Present fresh
  evidence, remaining limits, and next Epic connector design as a separate project.

## Spec coverage and planning self-review

| Approved spec section | Owning tasks |
| --- | --- |
| Identity/evidence/installation/launch-preference separation | 1, 3, 4, 7, 8 |
| Focused components and passive profile discovery | 1-6, 8 |
| Local scan, failed/partial discovery, drive status, scan-only | 3, 4, 8 |
| Atomic storage/migration/recovery/concurrency | 2, 3, 5 |
| Subject/generation/lifecycle/deletion/complete paging | 5, 6 |
| Deadlines/retries/limits/operation history | 5 |
| Existing game JSON and five new authenticated endpoints | 1, 6, 8 |
| Strict account views and honest offline/provider UI | 1, 8 |
| Launch selection/current-session compatibility | 7, 8 |
| Eight acceptance groups, TDD, review, full verification | All tasks, final 9 |
| No credentials/providers/unrelated rewrites/full-support claims | Global constraints, 6, 9 |

The five Review Focus cases are assigned explicit tests. Task interfaces and
record/property names must remain consistent; changing an interface requires
updating its consumers and this plan, not guessing locally. Major scope/design
changes go back to architectural review, not ad hoc implementation.

## Handoff gate

Written spec approved; this plan awaits user review. The user already selected
subagent-driven implementation with independent review for significant work;
preserve that method. After the user confirms this plan captures the desired
foundation, invoke subagent-driven-development and start baseline preparation.
Do not begin implementation or product dependency installation before approval.
