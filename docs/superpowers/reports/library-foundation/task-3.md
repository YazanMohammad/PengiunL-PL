# Task 3: Passive profile reads and reversible legacy migration

Date: 2026-10-05. Worktree: C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation.
Branch: feature/library-foundation. Base: 2d5afe3651f9220570cc85f338ad5ddd9f0ede27.

## Implemented

- LegacyStateReader takes an absolute state-file path, reads fresh detached JSON without saving, discovering profiles, opening installation/session paths, or invoking swappers. Missing file/directory returns a new empty AppState. JSON/model failures return redacted LegacyStateReadException with legacy_state_corrupt; inaccessible files return legacy_state_read_failed. Cancellation remains cancellation.
- StoredAccountCatalog returns immutable, detached Account copies through ILegacyStateReader. SessionBackupPath and LastLogin remain stored profile metadata; the reader never opens backup files.
- LibraryMigration performs its read and import inside the reviewed store transaction. A committed migration marker returns the exact input document, so subsequent calls neither read legacy hints nor increment revision/write the snapshot. Failed reads/commits remain retryable. Existing document arrays are retained and imported facts are appended; conflicting identities fail the store invariants rather than overwrite a card.
- Migrated associations are Inferred with null binding/subject. Launch mappings are untouched preferences and create no memberships/bindings. Historical installations are Unknown and stale irrespective of the old installed flag. The import timestamp is provided by TimeProvider in UTC.
- Existing public IDs and original PlatformGameId are preserved independently. Only strictly ASCII numeric Steam metadata IDs and exact known Riot IDs (valorant, league_of_legends, lor) keep stable internal keys; all other keys use legacy:<publicId>. No title matching, cross-platform matching, Epic/EA canonicalization, or case folding of product IDs.
- JsonStorageService gained only the approved optional injected directory and instance path fields. Default AppData/PenguinLauncher/state.json derivation, serialization options, LoadAsync/SaveAsync methods, and existing state behavior are unchanged. Tests always supply temporary roots.
- LibraryTestData supplies reusable synthetic legacy document, game, and account fixtures.

Controller ruling confirmed before reader guards: when a physical file exists, accounts must be present/non-null. Missing games/mappings can retain existing empty defaults; present null/malformed containers fail. Profile IDs must be nonblank and unique under existing case-insensitive account semantics; non-null empty display/platform-user strings remain legal.

## TDD evidence

All focused commands were run from the worktree root:

```powershell
dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~LibraryMigrationTests|FullyQualifiedName~StoredAccountCatalogTests' --verbosity minimal
```

Safety prerequisite characterization (not ownership RED):

```powershell
dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~StoredAccountCatalogTests' --verbosity minimal
```

Result: exit 0, 1 passed. InjectedLegacyRootWritesOnlyTemporaryDirectory uses SaveAsync and a fresh LoadAsync within TemporaryDirectory, checks the only fixture file is its injected state.json and checks unchanged camelCase/string-enum JSON. No default AppData/profile path was opened by this fixture; unchanged default derivation was inspected in the diff.

Initial skeleton contract compiled, then actual behavioral RED:
- Exit 1, 1 failed / 1 passed.
- MigrationNeverPromotesLegacyOwnersOrWritesLegacyState failed at the first observable migration assertion:
  Assert.True() Failure; Expected: True; Actual: False.
- Expected cause: EnsureAsync had no migration implementation, so LegacyMigrationComplete remained false. This was a real test failure, not compilation evidence.
- Temporary skeleton CS9113 unread-parameter warnings were present; they were eliminated by implementation.

First GREEN after import implementation:
- Exit 0, 2 passed.
- At this intermediate point catalog was still an empty skeleton and emitted its one unread-reader warning; no final cleanliness claim was made.

Passive-read/edge RED:
- First edge run with the catalog skeleton: exit 1, 13 failed / 18 passed. ProfilesAreDetachedAndDoNotInvokeSwappers expected 3 accounts, actual 0. Malformed/inaccessible files expected LegacyStateReadException, but the empty catalog returned success. MissingFileReturnsDetachedEmptyStateWithoutCreatingFiles surfaced DirectoryNotFoundException; RelativeLegacyPathIsRejected did not throw. FailedLegacyReadLeavesMigrationRetryable surfaced raw JsonException rather than the safe error.
- Implemented real catalog reads, then added the controller-confirmed missing-accounts and duplicate-account cases before reader guards.
- Reader guard RED: exit 1, 18 failed / 22 passed:
  - InaccessibleStateIsReadFailureNotDeletion: expected LegacyStateReadException, actual IOException containing the synthetic temporary path.
  - MalformedAccountFileIsReadFailureNotDeletion: all 13 data rows failed. Truncated JSON surfaced JsonException; accounts:null surfaced ArgumentNullException; a null account entry surfaced NullReferenceException; null document, absent accounts ({}, games-only), missing required record fields, blank account ID, undefined platform, null/malformed game or mapping containers otherwise returned success.
  - RelativeLegacyPathIsRejected: expected ArgumentException, no exception.
  - MissingFileReturnsDetachedEmptyStateWithoutCreatingFiles: DirectoryNotFoundException.
  - DuplicateProfileIdsFailRatherThanChooseAnIdentity: expected LegacyStateReadException, no exception.
  - FailedLegacyReadLeavesMigrationRetryable: expected LegacyStateReadException, actual JsonException.
- These failures traced to missing passive-reader guards, not fixture setup. Safe read exception translation and validation were added only after this run.

Focused GREEN after guards: exit 0, 40 passed. Nullable compiler diagnostics from the local validation helper were removed by annotating its false-return path with DoesNotReturnIf(false); no behavior changed. Added five already-correct characterization cases (missing-state migration once, two conflicting-identity rows, retained unresolved hints/case deduplication with historical uninstalled status, and malicious-looking public ID path containment). Final focused GREEN: exit 0, 45 passed, zero warnings.

Already-correct behavior was characterized, not manufactured as RED: idempotent marker skip, failed atomic commit retry, stable key selection, unknown/same-name identity separation, old-writer isolation, legal empty profile strings/optional game containers, cancellation propagation after real catalog reads, and detached/passive catalog behavior after real reads.

Fixture/tooling corrections excluded from behavioral RED:
- First safety test compilation lacked using Xunit (CS0246); compared with the existing tests, added the missing import, re-ran and passed.
- A later apply_patch insertion with insufficient context placed using directives at EOF (CS1529); compiler paths plus file inspection identified the misplaced imports. Moved imports to the existing using block before the behavioral edge runs. No production code was changed to address this fixture error.

## Fresh full verification after final production code

| Working directory | Command | Result |
| --- | --- | --- |
| Root | dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | Exit 0; 533 passed, 0 failed/skipped |
| src/penguinlauncher-ui | npm test -- --reporter=dot | Exit 0; 169 passed in 9 files |
| src/penguinlauncher-ui | npm run typecheck | Exit 0; both production and test TypeScript configurations |
| src/penguinlauncher-ui | npm run build | Exit 0; 1,988 modules; existing bundle names |
| Root | dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | Exit 0; 0 warnings/errors |
| Root | dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | Verified native exit 2; 165 baseline WHITESPACE diagnostics; no other logical diagnostics |
| Root | changed-file formatting command below | Exit 0 |
| Root | git diff --check | Exit 0 after proven generated-artifact normalization |

```powershell
dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal --include src/PenguinLauncher/Services/Library/LegacyStateReader.cs src/PenguinLauncher/Services/Library/StoredAccountCatalog.cs src/PenguinLauncher/Services/Library/LibraryMigration.cs src/PenguinLauncher/Services/Storage/JsonStorageService.cs tests/PenguinLauncher.Tests/Fixtures/LibraryTestData.cs tests/PenguinLauncher.Tests/Library/LibraryMigrationTests.cs tests/PenguinLauncher.Tests/Library/StoredAccountCatalogTests.cs
```

Formatter capture investigation: the first direct invocation returned tool/shell exit 1 with exactly 165 WHITESPACE-only messages. The baseline report used explicit native-exit capture. Re-ran the exact formatter with stdout/stderr captured, immediately recorded LASTEXITCODE, counted error\s+WHITESPACE, and explicitly exited with that native code. Output: Formatter native exit: 2; WHITESPACE diagnostics: 165; Other logical lines: 0; tool exit 2. The initial 1 was PowerShell execution-status conversion, not a changed formatter baseline. No baseline diagnostic was fixed or omitted. Existing nine npm advisories remain historical baseline evidence; no dependency install/audit/remediation was performed here.

UI generated artifact handling: build reproduced the known index.html CR/extra-CR drift and five blank CSS-string lines with spaces in index-B_76knR7.js. Read exact HEAD artifacts using git show through Process.StandardOutput. Removed CR characters for comparison and removed only whitespace-only JS lines; normalized bytes/text equaled exact committed content before restoring the two generated artifacts. This is the mechanical proven-equivalence exception, not a production behavior edit. A first capture helper used ProcessStartInfo.ArgumentList unavailable in Windows PowerShell/.NET Framework; it failed before file writes. Switched to the fixed known-path Arguments property, proved equivalence, then restored. Generated artifacts are absent from the final change.

## Files and self-review

Created:
- src/PenguinLauncher/Services/Library/LegacyStateReader.cs
- src/PenguinLauncher/Services/Library/StoredAccountCatalog.cs
- src/PenguinLauncher/Services/Library/LibraryMigration.cs
- tests/PenguinLauncher.Tests/Fixtures/LibraryTestData.cs
- tests/PenguinLauncher.Tests/Library/LibraryMigrationTests.cs
- tests/PenguinLauncher.Tests/Library/StoredAccountCatalogTests.cs

Modified:
- src/PenguinLauncher/Services/Storage/JsonStorageService.cs (injected root only)

Evidence:
- .superpowers/sdd/2026-10-05-library-foundation/task-3-report.md
- docs/superpowers/reports/library-foundation/task-3.md

Self-review inspected the production files, existing-storage diff, both test files, path usage and the task checklist. The only writable path reached by migration is the store's fixed root; game/account IDs never form paths. Malicious-looking public IDs remain metadata. Source state bytes, synthetic backup/session bytes and metadata bytes remain unchanged. Reader/catalog carry no scanner/swapper/process dependency; the rejecting swapper registered in the synthetic service container recorded zero operations. Projection returned zero eligible owners for migrated hints. Conflicting stable/public identities fail without setting the marker. Failed read and failed replacement both leave migration retryable. Reviewed no-op semantics preserve the exact input reference/revision. No implementation/helper/reviewer subagents were spawned.

No unresolved implementation concerns. DI/default library root registration is explicitly Task 4, endpoint/catalog consumption Task 6, and online providers remain out of scope. Controller independent review follows this implementer handoff.


## Review fix round 1: non-null blank game titles

Base: 3487f2f0370f327fa87993fc00832619e20335d5. The independent review found that reader validation rejected legal empty/whitespace Game.Name strings, causing passive account reads and migration to fail. The inherited snapshot-store validation also treated title metadata as a nonblank identity field. Controller confirmed the legacy Game model permits these non-null strings and explicitly authorized this narrow inherited store correction.

Systematic investigation inspected LegacyStateReader.Validate:83, LibrarySnapshotStore.Validate:200, and the legacy model/fixtures. Both predicates used nonblank checks for names, while title content is metadata and public/platform/product IDs carry identity. No title-based matching is introduced.

Before production edits, added literal empty-string and whitespace (" \\t\\r\\n ") rows covering passive reader/catalog, migration/projection and actual store commit/fresh-store round trip. Added null-title reader/migration regression coverage and null-name/empty-product-key store update and persisted-record characterization cases; those already-safe cases passed before the fix.

RED command (root):

```powershell
dotnet test tests/PenguinLauncher.Tests --filter 'FullyQualifiedName~LibraryMigrationTests|FullyQualifiedName~StoredAccountCatalogTests|FullyQualifiedName~LibrarySnapshotStoreTests' --verbosity minimal
```

Actual RED: exit 1, 6 failed / 135 passed, total 141; compilation succeeded without warnings. Both title data rows failed for each of:
- NonNullBlankGameTitlesCommitAndRoundTripVerbatim: LibraryStoreException, "Library storage operation failed."; stack points to LibrarySnapshotStore.Validate:200.
- BlankGameTitlesPreserveMetadataAndAllowPassiveProfileReads: LegacyStateReadException, "Stored profile data could not be read."; stack points to LegacyStateReader.Validate:83.
- BlankGameTitlesMigrateAndProjectVerbatim: the same LegacyStateReadException from Validate:83 during migration.

These were expected behavioral failures from the incorrect title predicates. Null-title and invalid-product-key cases were passing characterization; no correct behavior was broken to manufacture RED.

Minimal fix: changed only the name condition in each production validation method to game.Name is not null. Nonblank public IDs and platform/product key validation are retained. Titles are serialized, migrated, read and projected verbatim; no trimming, synthesized title, matching, storage rewrite or other policy change.

GREEN: re-ran the exact covering command above; exit 0, 141 passed, 0 failed/skipped, no compiler warnings.

Fresh full matrix after the final production fix:

| Working directory | Command | Result |
| --- | --- | --- |
| Root | dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal | Exit 0; 545 passed, 0 failed/skipped |
| src/penguinlauncher-ui | npm test -- --reporter=dot | Exit 0; 169 passed in 9 files |
| src/penguinlauncher-ui | npm run typecheck | Exit 0 |
| src/penguinlauncher-ui | npm run build | Exit 0; 1,988 modules, existing artifact names |
| Root | dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal | Exit 0; 0 warnings/errors |
| Root | dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal | Native exit 2; 165 baseline WHITESPACE diagnostics, other logical lines 0 |
| Root | changed-file command below | Exit 0 |
| Root | git diff --check | Exit 0 |

```powershell
dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal --include src/PenguinLauncher/Services/Library/LegacyStateReader.cs src/PenguinLauncher/Services/Library/LibrarySnapshotStore.cs tests/PenguinLauncher.Tests/Library/LibraryMigrationTests.cs tests/PenguinLauncher.Tests/Library/StoredAccountCatalogTests.cs tests/PenguinLauncher.Tests/Library/LibrarySnapshotStoreTests.cs
```

Full formatter used the previously documented stdout/stderr capture, immediate LASTEXITCODE recording, error\\s+WHITESPACE counting and explicit native-code exit. Output exactly: Formatter native exit: 2; WHITESPACE diagnostics: 165; Other logical lines: 0. Baseline formatting and the historical nine npm advisories remain unchanged.

The UI build again generated known CR/extra-CR HTML and blank-line CSS-string JS spaces. Exact git-show HEAD comparison after only the documented normalization proved equivalent before mechanical byte restoration; no generated artifact is included in this fix.

Changed production/test files: LegacyStateReader.cs, LibrarySnapshotStore.cs, StoredAccountCatalogTests.cs, LibraryMigrationTests.cs, LibrarySnapshotStoreTests.cs. Appended both task-3 reports. Self-review read the complete focused diff: two production predicate changes only; no identity checks removed. Tests prove exact title strings on disk, in detached profiles' source, migrated facts and projection, while null titles remain rejected without migration marker/revision changes or legacy byte writes. Source file bytes remain identical. No scanner, vendor/session, dependency, UI, endpoint or DI work was added; no child agents were spawned. Runtime wiring and real endpoint/UI integration remain assigned to Tasks 4/6/8; no vendor E2E claim is made. Controller re-review follows this focused fix.
