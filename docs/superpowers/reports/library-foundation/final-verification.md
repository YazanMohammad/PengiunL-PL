# Library foundation: final verification

Verification completed 2026-10-06 by /root/library_final_docs, after accepted
final-fix scoped review at de6d6c690daeb34810b624eb7fc132314e350f32.
This is branch verification, not native/vendor/release certification.

## Exact final matrix

All root commands ran in C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation.
UI directory: src/penguinlauncher-ui. Actual observed native exits:

| Command | Result |
| --- | --- |
| `dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal` | 0; passed701, failed0, skipped0, total701 |
| UI `npm test -- --reporter=dot` | 0; tests236, files13, all passed; no unhandled errors |
| UI `npm run typecheck` | 0; both production and test TypeScript configurations |
| UI `npm run build` | 0; Vite5.4.21, 1991 modules, HTML0.73kB/CSS26.01kB/JS355.69kB |
| `dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal` | 0; warnings0/errors0 |
| `dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal` | 2; 70 WHITESPACE diagnostics, Program.cs only |
| `git diff --check` | 0 after normalization/final documentation |
| `git diff --cached --check` | 0 for final scoped docs index |

Formatter failure remains explicit: unchanged Program.cs has70 diagnostics.
Earlier165 comprised Program70 and LaunchManager95; the approved launch/effects
extraction removed the latter. No unrelated formatting fix occurred. Git's
LF-to-CRLF notices concern checkout normalization, not build/test warnings.
Nine npm advisories and encoding deprecation are dated baseline records; npm
audit was not rerun or remediation claimed. No configured ESLint or native E2E
runner exists.

## Eight approved acceptance groups

The group text below is the exact approved acceptance list. Test files were
checked in the current source. Every named backend case ran in the passing701
suite; every named UI case ran in the passing236/13-file suite. These are whole
suite results, not invented per-group counts. Theory rows are included.
Backend paths abbreviated below are relative to tests/PenguinLauncher.Tests;
UI test paths are relative to src/penguinlauncher-ui.

### 1

No blanket/active-account fallback, mappings are not proof, unknown installation
remains visible in All, and strict account filtering/counts agree with backend.

- tests/PenguinLauncher.Tests/Library/LibraryProjectionTests.cs:
  InferredHintsDoNotBecomeOwners; UnknownInstallationIsNotReady;
  ActionsRequireKnownStatusAndValidatedMetadata; MissingInstallationObservationIsUnknown.
- Library/GameScannerServiceTests.cs: ScanDoesNotAssignAllPlatformAccounts;
  ScanMappingDoesNotProveOwnership; ScanDoesNotCallAccountSwapperDiscovery.
- Library/LaunchManagerLibraryTests.cs: MappedAccountIsNotAnOwner;
  UnknownInstallCannotInferInstall; InstalledCurrentSessionStillLaunches.
- UI tests/components/GameLibrary.test.tsx:
  UnknownOwnerNotCountedForSamePlatformAccount; UnknownInstallationAppearsOnlyInAll.
  tests/components/DialogPresentation.test.tsx: AccountManagerCountsOnlyMembershipEvidence.
  tests/lib/library.test.ts: legacy associations and inferred evidence never establish ownership.
  Automatic launch selection also excludes inferred/active-only candidates.

### 2

Stable identity, same-name different products, one product in two accounts,
account-specific removal, and no cross-platform merging/targeting.

- Library/LibraryProjectionTests.cs: OpaqueProductIdCaseIsDistinct;
  SameTitleAcrossPlatformsIsDistinct; TwoOwnersProduceOneCard;
  RemovingMembershipKeepsInstallation; MissingOrWrongPlatformAccountExcluded;
  ConflictingPublicIdsAreRejected.
- Library/LibraryMigrationTests.cs: UnknownIdStaysSeparate;
  OnlyEstablishedMetadataIdsUseStableKeys; ConflictingLegacyIdentityFailsWithoutCommitting.
- Library/LocalLibraryDiscoveryTests.cs:
  MigratedPublicIdentitySurvivesProductMetadataChanges;
  PublicIdentityNeverMatchesAcrossPlatforms; PublicIdentityIsCaseSensitiveAndNeverMatchesByTitle;
  EnrichedProductKeyOccupiedByDifferentCardFailsWithoutCommit.
- Library/LibrarySyncCoordinatorTests.cs: CompleteEmptyLibraryRemovesOnlyItsOwner.
  Library/LaunchManagerLibraryTests.cs: CrossPlatformExplicitTargetNeverSwaps.
  F1 app-account identity remains case-insensitive while product/subject/provider/
  binding identities remain exact; F2 shared metadata is covered below.

### 3

Successful complete pagination, repeated cursors, partial/malformed pages,
incorrect subject, explicitly empty success, cancellation, deadline/rate limit,
duplicate sync requests, and different-account concurrent commits.

- Library/LibrarySyncCoordinatorTests.cs: CompleteTwoPagesCommitBothGames;
  InvalidPagesKeepPriorMembership (subject, cursor, duplicate, null_title, partial,
  complete_cursor, revision, default_products, negative_bytes, oversize, products);
  PartialSecondPageCannotReplaceLastGoodSnapshot; CompleteEmptyLibraryRemovesOnlyItsOwner;
  RetryAfterHonoredWithinTwoMinuteBudget; RetryAfterBeyondBudgetStopsAtTwoMinutes;
  ThirdTransientFailureStops; RetryBudgetIsSharedAcrossPages;
  ThirtySecondCallDeadlineCancels; AuthenticationFailureDoesNotRetry;
  Exactly100000ProductsAreCommittedWithoutTruncation; ExactPageByteBoundaryAllowed.
- Library/LibrarySyncLifecycleTests.cs: SameBindingReturnsSameOperationId;
  OnlyTwoProvidersRunConcurrently; DifferentAccountCommitsDoNotClobber;
  QueuedOperationHasTwoMinuteBudgetIncludingWait;
  ProviderDeadlineIsTerminalBeforeBlockedHealthCleanup;
  QueuedOverallDeadlineIsTerminalBeforeBlockedHealthCleanup;
  RequestCancellationDoesNotCancelSharedWork; ShutdownCancelsAndObservesAllWork;
  IgnoringProviderRetainsSlotsAndBindingUntilLateFaultObserved.
- Endpoints/LibraryEndpointsTests.cs: SyncIs202WithReusableOperationId (one provider fetch).
  These prove synthetic provider contracts, not live rate limits/vendor APIs.

### 4

Disconnect/reconnect/deletion during fetch and immediately before commit;
obsolete results cannot repopulate a disabled binding.

- Library/LibrarySyncLifecycleTests.cs:
  DisconnectCancelsOnlyAfterGenerationIsDurable (held fetch);
  InvalidationAfterLastPageBeforeCommitWins (disconnect/reconnect/delete rows);
  CommitWinningBeforeDisconnectRetainsNewCache;
  FailedDisconnectReplacementDoesNotCancelOrInvalidate;
  MixedCaseDisconnectDurablyInvalidatesAndCancelsButRetainsDisplay;
  CommitTreatsProfileCasingAsSameIdentityButRejectsDeletionOrPlatformChange.
- Endpoints/LibraryAccountDeletionTests.cs: DeletionInvalidatesBeforeProfileRemoval
  (exact and mixed-case rows); FailedProfileDeletionKeepsSyncDisabled;
  FailedInvalidationNeverRemovesProfile.
- Durable generations and store transaction barriers, not sleeps or native
  profile manipulation, establish the before/after-commit ordering.

### 5

Offline startup, stale display, failed refresh retaining games, unknown drive
status, partial local scan, uninstall without losing membership, and entitlement
removal without losing an installation.

- Library/LibrarySyncLifecycleTests.cs: RestartMarksInterruptedWithoutProviderCalls;
  DisconnectKeepsCachedGamesAndIsIdempotent.
  Library/LibraryProjectionTests.cs:
  FailedOrInterruptedAttemptMarksRetainedMembershipStale;
  DisconnectedOwnerCannotAutoSelect; RemovingMembershipKeepsInstallation.
- Library/LocalLibraryDiscoveryTests.cs: UnavailableDriveBecomesUnknown;
  AccessDeniedIsNotAbsence; SuccessfulAbsenceRemovesInstallNotMembership;
  PartialEmptyScanDoesNotClearOtherLocations; CompleteCoveredRootOnlyChangesThatRoot;
  SkippedLauncherDoesNotEraseAccountLibrary; FailedLocalScanRetainsOnlineLibrary;
  UnsuccessfulPayloadCannotReplaceMetadata.
- Library/LibrarySyncCoordinatorTests.cs: FailedReplacementCannotReportSuccessOrLoseLastGood;
  PartialSecondPageCannotReplaceLastGoodSnapshot.
- UI tests/hooks/useGames.test.tsx: FailedRefreshKeepsRenderedLibrary.
  tests/components/GameLibrary.test.tsx:
  AccountStatusAndFailedRefreshKeepTitlesAndNavigationUsable;
  DisconnectedCachedOwnerIsExplicitNotAutomaticCandidate.
- F2 LibrarySyncMetadataTests.cs cases preserve artwork/platform/validated
  action facts and both owners through sparse complete refresh.
  Unavailable-drive/access-denied are injected Unknown contracts; the physical
  probe test only checks ordinary existing/missing temporary paths, not real ACL
  failures or a disconnected drive.

### 6

Atomic-write faults at staging/flush/replace, recovery, corrupt/newer schemas,
lock contention, restart interruption, no secrets in serialization/errors,
and idempotent migration without modifying legacy/vendor files.

- Library/LibrarySnapshotStoreTests.cs: FailedReplacePreservesCommittedSnapshot;
  FlushFailureNeverCommits (staging/flush); TwoStoreInstancesKeepBothAccountUpdates;
  LockDeadlineIsBounded; InProcessLockUsesSameDeadline;
  CorruptPrimaryRecoversLastValidBackup; RepairPreservesLastValidBackup;
  MissingPrimaryRecoversBackup; BothFilesCorruptAreUntouched;
  NewerSchemaCannotBeOverwritten; NewerSchemaIsDetectedBeforeIncompatibleFields;
  InvalidPersistedRecordsFailClosed; AbandonedStagingIsNotImported;
  CancellationBeforeReplacementLeavesOldSnapshot;
  CommittedResultSurvivesLateCancellationOrCleanupFailure;
  ReadFailureHasSafeCode; LockReleaseFailureCannotHideDurableCommit;
  NullPlatformMetadataInPrimaryRecoversValidBackupWithoutChangingFiles.
- Library/LibraryMigrationTests.cs: MigrationNeverPromotesLegacyOwnersOrWritesLegacyState;
  SecondMigrationDoesNotReimportChangedLegacyHints;
  FailedLegacyReadLeavesMigrationRetryable; OldWriterCannotOverwriteLibraryMembership;
  BlankGameTitlesMigrateAndProjectVerbatim.
- Library/LibrarySyncLifecycleTests.cs: RestartMarksInterruptedWithoutProviderCalls;
  Finished101EvictsOldest.
  Library/LibrarySyncCoordinatorTests.cs: ProviderExceptionCannotPublishRawResponseAsCode.
  Endpoints/LibraryAccountDeletionTests.cs: SyncErrorCannotExposeSecretCanary;
  StoredProfileFailureIsSafeAtActualHandlers.
- Source inspection of Models/Library/LibraryModels.cs confirms the serialized
  record fields contain no credential/token/session payload or raw response;
  migration fixture verifies byte-preserved synthetic legacy/session/metadata files.
  There is no claim of live-vendor-file or credential-vault validation.

### 7

Real HTTP route wiring with test services, missing local API authentication,
capability/unconnected/unknown-account errors, and existing JSON fields.

- Endpoints/LibraryEndpointsTests.cs: MissingLocalTokenRejectsBeforeHandler;
  UnknownAccountIs404; NoProviderIs409; UnconnectedAccountIs409;
  SyncIs202WithReusableOperationId; UnknownOperationIs404;
  StoredAccountsReadDoesNotCapture; ExistingGameEndpointsReturnArrayWithLegacyFields;
  RealGameReadDoesNotCallLegacyDiscoveryOrProvider;
  DisconnectExistingUnboundAccountIsIdempotent;
  ProductionRegistrationContainsNoOnlineProvider;
  ProviderFaultOperationAndDrainingResponseStaySafe; StoppedCoordinatorIsSafe409;
  CorruptSnapshotsFailSafely.
- Models/JsonContractTests.cs: Game_DtoContract_UsesCamelCaseAndStringPlatform;
  ProjectedLegacyIdentityPreservesOriginalPlatformMetadata;
  MembershipDtoUsesCamelCaseAndEvidenceStrings;
  LegacyGameJsonWithoutAdditiveFieldsStillDeserializes;
  ExplicitProjectionOverridesSurviveRecordCopyAndJsonRoundTrip.
- Fixtures apply actual endpoint extensions and the local boundary with temporary
  storage/synthetic scanners/providers/swappers. Production registration resolution
  proves empty providers and same hosted singleton without starting it or reading
  AppData. Passive GET and explicit local-rescan routes assert zero provider calls,
  zero capture/swap/removal calls, and unchanged legacy bytes.

### 8

Real React interaction tests for status/actions, account switching, filters,
refresh failure, polling cleanup, stale local API sessions, and launch selection.

- UI tests/components/LibrarySyncStatus.test.tsx:
  ProviderUnavailableHasExplanationNotConnectButton;
  SyncStartsOnlyFromExplicitButtonAndBusyDisablesControls;
  CachedErrorIsAccessibleAndDisconnectIsExplicit;
  ConnectedLocalOnlyAccountCanStartItsFirstSyncWithoutSuccessTimestamp;
  MissingStatusDoesNotInventLocalOnlyEvidence; UnconnectedAccountHasNoUsableSync.
- tests/hooks/useLibrarySync.test.tsx:
  PassiveRunningStatusExplicitlyTracksExistingSyncAndRefreshesOnSuccess;
  SyncPollsUntilSuccessThenRefreshesOnce;
  PollingNeverOverlapsAndRepeatedClicksDoNotDuplicateSync;
  UnmountAbortsAndStopsPolling; AccountSwitchIgnoresOldCompletion;
  ApiSessionRotationIgnoresOldResults; StrictModeDoesNotDuplicateSync;
  DisconnectCancelsOldCompletionAndRefreshesCachedProjection;
  UnsupportedStatusCannotStartSync; PollingErrorStopsAndPreservesCachedStatus.
- tests/hooks/useGames.test.tsx: LibraryReadUsesPassiveAccountsOnly;
  SessionRotationIgnoresLateGamesAndPassiveAccounts; LatestRefreshWinsAndUnmountAborts;
  FailedRefreshKeepsRenderedLibrary.
- tests/components/GameLibrary.test.tsx includes the group1/5 named cases,
  targets the selected standby account and skips automatic preflight;
  asks for a profile before launching a multi-owner title;
  honors a server preflight conflict before a launch;
  filters installation state and retains Linux-native navigation;
  paginates 80 then 180 then all and resets on search;
  ReplacementToastKeepsItsOwn4500MillisecondDuration; UnmountClearsTheOwnedToastTimeout;
  UnmountedPending%sLaunch%sHasNoToastTimerOrAccountRefresh (four direct/conflict,
  resolve/reject rows under StrictMode).
- Real components/hooks execute with injected API/data boundaries. Controller
  synthetic desktop/narrow browser observations are in task-8.md and the main
  outcome report; this worker did not repeat browser/native checks.

## Additional final findings: RED/GREEN and review gate

These historical regressions were observed before their fixes, preserved in
[final-fixes.md](final-fixes.md); this final worker reran full suites after the
accepted independent scoped review, rather than manufacturing fresh RED.

| Finding | Actual regression names/rows | Pre-fix failure; focused GREEN evidence |
| --- | --- | --- |
| F1 | MixedCaseProfileBindingAndMembershipSyncAndStatusAgree; MixedCaseDisconnectDurablyInvalidatesAndCancelsButRetainsDisplay; CommitTreatsProfileCasingAsSameIdentityButRejectsDeletionOrPlatformChange; DeletionInvalidatesBeforeProfileRemoval | RED4 fail/3 pass; GREEN85; final focused F1-F3 together16 |
| F2 | SparseCompleteSyncPreservesSharedInstalledUriAndMetadataForBothOwners; ReconcilesActionUriAndValidationAsOneUnit; ReconciliationStillRejectsConflictingPublicIdentity, LibrarySyncMetadataTests.cs | RED5 fail/3 pass; GREEN78 sync+launch cases |
| F3 | StatusReadCrossingSuccessfulCompletionUsesCommittedHealth, LibrarySyncLifecycleTests.cs | RED1; full GREEN696 at correction; final focused included |
| F4 | PassiveRunningStatusExplicitlyTracksExistingSyncAndRefreshesOnSuccess, real hook/status; SyncIs202WithReusableOperationId, HTTP | RED1 fail/11 pass; GREEN24 UI + HTTP1 |
| F5 | Four UnmountedPending direct/conflict resolve/reject rows, GameLibrary.test.tsx | completed behavioral RED4; GREEN38 component cases; fixture/timer setup failures preserved separately |
| F6 | InvalidBindingsAreRejected; InvalidPersistedRecordsFailClosed; NullPlatformMetadataInPrimaryRecoversValidBackupWithoutChangingFiles; AbsentOrEmptyPlatformMetadataRemainsCompatibleThroughUpdate | RED3 fail/92 pass; GREEN95 |

[whole-branch-review.md](whole-branch-review.md) preserves the original
not-ready verdict, all findings/declined scope, and independent scoped verdict:
F1-F6 addressed, no new Critical/Important defect. Reviewers inspected source/
tests/artifacts; they did not rerun suites. This final matrix supplies that gate.

## Fresh generated artifact proof

Actual fresh Vite HTML references /assets/index-B6kHDY5V.js and
/assets/index-QBSyK8ab.css. Actual byte arrays were compared against
`git show HEAD:<path>`, before any artifact write. Exactly15 HTML CR characters
and10 JS spaces were removed; five JS whitespace-only lines277/281/285/289/293
contained two spaces each inside CSS templates between complete rules. Lines,
braces and rule boundaries remain. CSS had zero CR/blank-space drift and was not
changed. All normalized HTML/JS/CSS bytes equal accepted HEAD exactly; all three
non-whitespace comparisons are true. Fresh matching artifacts were retained,
no old bundle restored, and no tracked generated change remains.

| Artifact | Fresh raw bytes / normalized bytes | Fresh raw SHA256 | Normalized and HEAD SHA256 |
| --- | --- | --- | --- |
| index.html | 729 / 714 | 6c31f4efc47e6e6e435f5930308a95ab33e4ae0d607aed54e9ad983d71058812 | c3d433e28914dd5b6ee196bbb63c4bc6008a222f58d36f008a47305979ece961 |
| index-B6kHDY5V.js | 355701 / 355691 | a8e1a6268eaad52d5a6645cb4f1ab0d36b2b8a1374a415618e369ae8dcff8e37 | f427ca5c95960ed85514208bf8dcce14a7f1af809f671f4099811725c6b27733 |
| index-QBSyK8ab.css | 26013 / 26013 | 291372a8e0a2b4de39606b28e5c447fc95dbbd09263fae41b4e9d4fe6057139c | 291372a8e0a2b4de39606b28e5c447fc95dbbd09263fae41b4e9d4fe6057139c |

An initial proof script incorrectly expected ten spaces per line and exited1
before any write. Literal context inspection showed two per line; the controller
confirmed ten total. A one-off shell diagnostic hit native-argument quote parsing
and did not inspect/modify artifacts. Systematic debugging corrected only the
proof setup; strict actual-count/byte comparison then exited0. These are tooling
setup failures, not hidden product/test failures. The scoped review's earlier
license-comment wording is corrected with attribution in both durable and ignored
final-fix reports, preserving all pre-fix evidence.

The supplemental documentation audit initially failed its own acceptance-list
extraction because it expected blank-line item separators and did not normalize
CRLF input. The source list uses adjacent numbered items. After correcting that
read-only parser, it confirms14 exact rulings in order, all8 exact acceptance
texts, mirror equality, roadmap8a-only changes, existing local links and unchanged
normalized artifact bytes. These setup attempts changed no product or test code.

## Evidence limits

Production providers remain empty; all providers/games/accounts in tests are
synthetic, filesystem operations use injected temporary roots, and launch effects
end at recording seams. No real AppData/drive disconnection/ACL fault, vendor
sign-in/session capture/swap/delete, native Photino/game launch, online license
availability or package startup was exercised. Earlier native smoke was
policy-blocked and not retried/bypassed. Atomic test faults do not certify power
loss. Permanent cancellation-ignoring provider disposal can remain delayed.
Only the approved library foundation and roadmap8a status are covered; security,
legacy persistence/session recovery, actual connectors and release readiness
remain separate work.
