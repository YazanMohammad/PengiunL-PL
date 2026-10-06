# Library foundation: independent whole-branch review

Reviewed range: `c0c2de3e173683822e872d1e18315db8d00d437f..6cb4ae0d0dde41389eae0650d6210e4beabc82e8`.
Reviewer: fresh `/root/library_final_review`, gpt-6-astra/high.
Final verdict delivered after external usage-limit interruption and explicit user resume on 2026-10-06.

## Scope and verdict

Read approved spec/plan, complete ledger, baseline and Tasks 1-8 reports,
changed source/tests, relevant surrounding integration, and whole-branch package.
Package checked against `git diff --unified=10` after removing report header and
normalizing CR. HTML references CrOjOpYu JS and QBSyK8ab CSS; compiled membership,
status, polling, first-sync and toast logic agrees with source. No bundled
third-party readability audit. No source/index/HEAD mutations or suite reruns.

**Not ready to merge at reviewed HEAD.** No Critical finding identified; two
Important coordinator integration defects require regressions and scoped
re-review. Four Minor findings are explicitly retained below. Task 9's final
post-review verification and documentation were pending at this verdict.

Reported evidence at reviewed HEAD: backend681/UI231 across13 files; typecheck,
UI build and Release build exit0/zero build warnings/errors. Full formatter
native2 with70 unchanged Program diagnostics. These are prior execution reports,
not tests rerun by this reviewer or final post-review verification.

## Strengths

- Membership, installation and launch preference are consistently separated;
  blanket-owner and active-account fallbacks are removed.
- Transactional detached snapshots, cross-instance locking, atomic replacement,
  conservative recovery and byte-preserving inferred migration are tested.
- Sync tests use real temporary storage, deterministic deadlines, concurrent
  commits, invalidation barriers and non-cooperative draining. HTTP tests use
  actual route/auth extensions; launch tests terminate native effects at a seam.
- Production providers remain empty; synthetic and native/vendor coverage are
  distinguished.

## Important findings

### F1: app-account casing across lifecycle

Evidence: `LibrarySyncCoordinator.cs` StartSyncAsync40-42, CheckBindingAsync223,
DisconnectAsync241-253, GetStatusAsync265-266 use ordinal `==`, unlike store and
projection's case-insensitive app-account identity. Profile `a` with binding
AppAccountId `A` can display eligible membership but cannot find a sync/status
binding. Disconnecting `a` can succeed without disabling `A`; it remains eligible
for automatic selection.

Approach: consistently use existing case-insensitive app-account equality in
lookup, commit check, invalidation and cancellation. Preserve exact product,
subject, provider and binding identities. Resolve route account to canonical
stored profile where existing removal needs it.

Affected: coordinator and targeted deletion integration. Moderate lifecycle
change risk, no schema change. Regression tests: mixed profile/binding/membership
casing through status, sync, disconnect and deletion; durable generation and
CanAutoSelect false after disconnect; commit-time casing-only change, genuine
deletion and cross-platform rejection.

### F2: sparse sync removes established shared metadata/actions

Evidence: `LibrarySyncCoordinator.cs` RunAsync commit96-100 replaces the whole
record with `merged[game.Key] = game`. Valid provider results can omit artwork,
URI and platform metadata. An installed URI-only game becomes unavailable, a
path-based game loses preferred protocol, and all accounts sharing it lose the
same metadata. Local discovery already preserves fallbacks; spec requires their
preservation.

Approach: reconcile same-key optional metadata when provider supplies none.
Validated URI and validation flag must remain one unit: never validate a new
unvalidated URI with an old flag. Preserve identity-conflict rejection and
account-scoped membership replacement.

Affected: coordinator, projection and launch integration. Moderate provenance
risk. Tests: sparse complete page over installed same-key URI/metadata/artwork
with another account's membership; preserved actions for both owners; old
validated install, new validated replacement, and conflicting public identity.

## Minor findings and explicit deferred triage

### F3: status read crossing successful completion

Evidence: GetStatusAsync262-272 reads old active health then terminal success;
null FailureCode becomes sync_interrupted, falsely showing refresh_failed and
potentially old last-success. Disk/membership remain correct; next coherent read
repairs display. Small status-path risk. Distinguish success from interrupted
absence, preferably reread committed health without holding gate across I/O.
Test controlled read/completion barrier, cached/no failure/committed timestamp.

### F4: passive syncing action is ambiguous

Evidence: LibrarySyncStatus13/25 and useLibrarySync admission: syncing/canSync
true/busyfalse enables Sync library. POST reuses current operation, not duplicate
provider work; it lets the view resume tracking. Low UI risk. Make tracking
explicit and test, or disable only with a passive-status refresh path (otherwise
stale syncing can strand the view). Test exact passive fixture, operation reuse,
one provider fetch. Qualify Task8 preview's blanket disabled-controls statement.

### F5: late launch continuation recreates unmounted toast timer

Evidence: GameLibrary52-54/165-171 cleanup handles existing timer, but pending
launch completion213/244 can create another after unmount. Existing regression
resolved before unmount. Bounded leak/post-unmount update/test-teardown risk, not
ownership corruption. Low lifecycle change risk: guard toast and relevant
continuation updates with lifetime ownership, preserve authorized backend work.
Test held launch resolve/reject after unmount: no timer or refresh; retain
StrictMode and replacement-duration tests.

### F6: persisted null platform metadata bypasses validation

Evidence: LibrarySnapshotStore.Validate200 accepts explicit null PlatformGameId;
projection62 forwards it; GameLibrary146 dereferences it while searching.
Migration/provider validation already reject null. Low validation risk: reject
null while preserving legal absent/empty-string default. Test Update and persisted
primary null, valid-backup recovery and absent/empty compatibility.

## Eight acceptance groups at reviewed HEAD

| Group | Verdict and evidence |
| --- | --- |
| 1: fallbacks/counts/Unknown | Verified: InferredHintsDoNotBecomeOwners, scanner fallback regressions, MappedAccountIsNotAnOwner, UnknownOwnerNotCountedForSamePlatformAccount, AccountManagerCountsOnlyMembershipEvidence, UnknownInstallationAppearsOnlyInAll |
| 2: identity/two owners/removal/platform | Verified with F1 integration gap; opaque-case, same-title/platform, public-ID transition, two-owner/removal tests meaningful |
| 3: pages/deadlines/reuse/concurrent commits | Verified tested contracts: InvalidPagesKeepPriorMembership, CompleteTwoPagesCommitBothGames, CompleteEmptyLibraryRemovesOnlyItsOwner, retry/deadline tests, SameBindingReturnsSameOperationId, DifferentAccountCommitsDoNotClobber; F2 reconciliation missing |
| 4: invalidation | Gap F1 mixed-case lifecycle; existing exact-case barriers correctly prove generation and deletion ordering |
| 5: offline/independent removal | Verified with F2 action-metadata gap; local discovery/cache retention/removal tests sound; real drive/ACL faults simulated |
| 6: storage/recovery/interruption/migration/errors | Verified with F6 minor null-validation gap; meaningful atomic fault/concurrency/recovery, restart, safe-code and byte-preserving/idempotent migration tests |
| 7: HTTP/auth/compatibility | Verified current cases using actual extensions/local boundary, empty providers, safe failures and old array fields; add F1 route coverage |
| 8: React/lifecycle | Verified with F4/F5 minor gaps; real interactions/hooks cover filtering, first sync, errors, account/session changes, StrictMode, polling and navigation |

## Cannot verify

Final post-review matrix/fresh generated-artifact comparison still pending.
Native Photino, vendor authentication/library completeness/licenses/session
restoration/game startup unverified. Filesystem tests do not certify power loss
or real unplugged-drive/ACL behavior. Cancellation-ignoring providers can delay
disposal indefinitely. Browser observations are controller-recorded synthetic
checks, not this reviewer's browser session.

## Declined to judge (not silently resolved)

- Real Epic/EA/Steam/Riot connectors: separate approved later projects, none ship.
- General legacy-state transactions/session backups: separate roadmap projects;
  this review checked new integration boundaries.
- Existing command/URI hardening and unrelated exception redaction: separate
  roadmap projects; new library failures/targeting reviewed.
- Existing Linux scanner name deduplication: unchanged; subsystem identity reviewed.
- Nine baseline npm advisories and formatter diagnostics: not this remediation scope.
- v0.1.0 release/full original roadmap completion: release predates this unmerged
  foundation; this branch implements only the foundation.

## Follow-up

Controller confirmed F1/F2 against actual source. One focused fix wave and one
scoped independent re-review follow; final verdict will be appended, not silently
replace the original findings or pre-fix evidence.

## Scoped final-fix re-review (2026-10-06)

Fresh independent `/root/library_final_rereview`, gpt-6.1-sol/high, reviewed
`6cb4ae0d0dde41389eae0650d6210e4beabc82e8..de6d6c690daeb34810b624eb7fc132314e350f32`
using the fix package through EOF, source/tests/report and bounded generated-code
contexts. Read-only; no tests rerun. No third-party framework readability audit.

- F1 ADDRESSED: coordinator40/42/223/257/260/269/282 app-account comparisons,
  canonical deletion136/142/145, lifecycle38/57/86 and deletion18 regressions.
- F2 ADDRESSED: coordinator99/100/232 reconciliation, metadata tests18/60/84
  shared owners, URI-only actual synthetic launch, five URI/flag cases and conflicts.
- F3 ADDRESSED: coordinator288-293 one fresh success-health read outside gate;
  lifecycle12 controlled stale-read barrier verifies cache/error/timestamp.
- F4 ADDRESSED: LibrarySyncStatus25 explicit Track sync; useLibrarySync test28
  real interaction, no implicit POST/poll, one refresh; endpoint test53 operation
  reuse/one provider call. Historic preview claim qualified in final-fixes210.
- F5 ADDRESSED: GameLibrary53/172/214/225/238/257/267 lifetime guards; tests32
  four held direct/conflict resolve/reject cases, exact arguments/no timer/refresh;
  replacement-duration test60 retained.
- F6 ADDRESSED: store200 null validation, model14 empty default; store
  tests164/192/335/450/469 rejection/backup/byte preservation/absent-empty compatibility.

**All six findings addressed; no new Critical/Important breakage identified.**
One Minor documentation correction: final-fixes355 calls normalized blank lines
license comments; actual B6kHDY5V JS277/281/285/289/293 places them inside generated
CSS templates between complete rules. Rule boundaries preserved, no identified
functional defect. Task9 documentation must correct this description.

Reported final wave701 backend/236 UI13files/typechecks/builds0/formatter2 baseline70
agrees with regression assertions. Worker/durable reports byte-equivalent.
Compiled asset identity/HTML links/tracking/lifetime logic inspected; actual
fresh rebuild equivalence remained worker evidence pending Task9's final rebuild.
No new out-of-scope observations. Native/vendor/AppData effects still unverified.
Final Task9 matrix and documentation handoff remain pending after this verdict.

## Final Task 9 verification/documentation gate (2026-10-06)

After the accepted scoped re-review at de6d6c6, /root/library_final_docs ran the
entire final matrix freshly: Release backend701/701 (failed0/skipped0), UI236/236
across13 files, typecheck/UI build/Release build exit0 (Release warnings0/errors0).
Full formatter native2 retains70 unchanged Program.cs-only WHITESPACE diagnostics;
working and final scoped staged diff checks exit0. This worker execution evidence
is separate from the read-only independent review above.

Fresh Vite HTML links B6kHDY5V JS and QBSyK8ab CSS; actual normalized HTML/JS/CSS
bytes all equal accepted HEAD. Proven drift was15 raw HTML CR and five JS
CSS-template blank lines with two spaces each (ten total), at277/281/285/289/293.
Complete CSS rule boundaries are preserved, CSS unchanged, no old bundle restored.
The scoped review's Minor license-comment description correction is applied and
attributed in final-fixes.md and its ignored worker mirror; original failures,
review findings and verdict remain intact.

[Final verification](final-verification.md) maps all eight exact acceptance
groups to actual test files/names, observed results, artifact hashes and limits.
[Outcome](../2026-10-05-library-foundation.md) retains all fourteen controller
rulings in ledger order with reasons/costs. README distinguishes this UNRELEASED
branch from published v0.1.0; only roadmap row8a changes. No live-provider/native/
AppData operation, merge, push, package or release occurred. Remaining native,
vendor, real-drive/ACL, cancellation-cooperation and roadmap limits remain.
Controller final handoff verification remains the controller's responsibility.
