# Account-library foundation outcome

Planned report date: 2026-10-05. Completed verification/documentation: 2026-10-06.
Branch: `feature/library-foundation`; worktree: `C:/Users/Yzn/Desktop/PengiunL-PL/.worktrees/library-foundation`.
Source baseline: `c0c2de3e173683822e872d1e18315db8d00d437f`; execution base: `e57d94a`.
Accepted final-fix/report HEAD before this documentation commit:
`de6d6c690daeb34810b624eb7fc132314e350f32` (behavior through `4b22f5e`).

## Outcome and release boundary

The approved foundation separates evidence-based account membership, local
installation observations, and launch preferences. Tasks 1-8 and final review
fixes F1-F6 are implemented and independently reviewed; the fresh post-fix matrix
below verifies the current branch. This is UNRELEASED source work, not the
published v0.1.0 package, real Epic/EA/Steam/Riot library support, completion of
the whole original audit roadmap, or a security/native runtime certification.
No merge, push, package, or release was performed.

Eligible AuthenticatedLibrary/validated LocalLibraryCache membership alone
drives account views/counts and automatic launch candidates. Inferred scanner,
legacy mapping, or active-session hints never become ownership. Counts can be
intentionally lower. Known installations remain independent; Unknown is All-only
and offers neither action. Disconnected cached members remain displayable and
explicitly selectable where eligible, never automatic swap candidates. An
unverified installed title may use a same-platform launch preference/current
session without asserting ownership; verified entries require eligible targets.

Reads use a passive stored-profile catalog and cached projection; explicit local
rescan/scan-only inspect real files and can write the library cache, but do not
capture/swap sessions, authenticate, or start online provider work. Explicit sync
and Track sync are supported foundation contracts. Production registration
contains zero online providers and no vendor Connect/sign-in flow.

## Architecture and persistence scope

Focused Models/Library records and Services/Library components provide opaque
case-sensitive platform/product identity, passive legacy reads/idempotent
migration, conservative local discovery/probing, pure projection, atomic
snapshot storage, lifecycle-owned sync, and launch policy. Existing games remain
array DTOs with original fields plus membership/status/action fields. Five
authenticated /api/library routes expose passive accounts/status, explicit sync,
operation status and disconnect. Metadata/install facts and complete
binding-scoped memberships combine in projection; projected games are never
written to legacy state.json.

The new store writes %APPDATA%/PenguinLauncher/library/library-v1.json, retaining
library-v1.backup.json. Locked reload/update, detached immutable records, staging,
flush and atomic replacement are tested. Corrupt/missing primary can read a
valid backup without read-time file changes; corrupt primary+backup and newer
schemas fail closed. This is only the new library store: legacy state/profile
writes, vendor files and sensitive session backups are not made transactional,
encrypted or secure. Record fields contain no credential/token/session payload
or raw vendor response.

Sync commits require complete pages, matching subject/generation/platform and
existing account. Single-flight binding admission, two physical provider slots,
2-minute overall and 30-second call deadlines, two transient retries total,
100,000 products and 10 MiB/call limits, and newest 100 finished in-memory
operations are tested. Cancellation-ignoring work retains slot/binding exclusion
until drain; a permanently uncooperative provider can delay disposal indefinitely.
Future connectors must prove cancellation and validated actions independently.

## Fresh final matrix (2026-10-06)

Root commands ran in the isolated worktree; UI commands in src/penguinlauncher-ui.
Each native exit was captured immediately in a task-local variable.

| Exact command | Observed final result |
| --- | --- |
| `dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal` | exit 0; 701 passed, 0 failed, 0 skipped |
| UI: `npm test -- --reporter=dot` | exit 0; 236 passed across 13 files; no failures |
| UI: `npm run typecheck` | exit 0 |
| UI: `npm run build` | exit 0; 1991 modules; matching B6kHDY5V JS / QBSyK8ab CSS |
| `dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal` | exit 0; 0 warnings, 0 errors |
| `dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal` | native exit 2; exactly 70 WHITESPACE diagnostics, all unchanged Program.cs |
| `git diff --check` | exit 0 after proven generated whitespace normalization and final docs edits |
| `git diff --cached --check` | exit 0 for the final scoped documentation index |

Formatter is a visible baseline failure, not a passing check. The foundation
started with 165 diagnostics: 95 LaunchManager diagnostics disappeared through
the approved launch extraction; remaining 70 Program diagnostics were not fixed.
Nine npm advisories (3 moderate/6 high) and whatwg-encoding deprecation are dated
dependency-install baseline evidence, not a fresh audit or remediation. No
ESLint or native/browser E2E runner is configured.

[Final acceptance mapping/artifact hashes](library-foundation/final-verification.md)
records actual test names and limits. [Baseline](library-foundation/baseline.md),
[Tasks 1-8](library-foundation/task-1.md) (and sibling task-2 through task-8 reports),
[final regressions](library-foundation/final-fixes.md), and
[original review plus scoped/final gates](library-foundation/whole-branch-review.md)
preserve chronology and pre-fix failures.

## Review and synthetic browser evidence

The independent whole-branch review at 6cb4ae0 identified two Important and four
Minor findings. F1 casing lifecycle, F2 sparse shared metadata/actions, F3 crossed
status-success read, F4 explicit Track sync, F5 late unmounted launch continuation
and F6 null platform metadata each received meaningful failing regressions and
focused fixes. Independent scoped re-review through de6d6c6 found all six
addressed, no new Critical/Important breakage; the original not-ready verdict and
RED/setup failures remain preserved. Its one documentation correction about JS
whitespace location is attributed and corrected, with rule boundaries retained.

Controller-recorded Task 8 synthetic browser checks used desktop 1280x900 and
narrow 390x900 wrappers, intercepted APIs, and observed grid/list/details,
strict sidebar/manager counts, Unknown disabled actions, cached/disconnected
guidance, explicit success/failure retaining cached titles, preference labeling,
pagination/search/sort, and first-sync local_only with canSync=true. Screenshots
exist in the tool transcript, not invented durable PNGs. First-sync fixture
observed explicit Syncing then Cached; warnings/errors were [] with limit20.
These are prior controller observations, not this final worker's browser run or
native Photino validation. The historical blanket disabled-sync claim applies
to unavailable/disconnected or owned-busy fixtures; passive syncing canSync=true
now deliberately offers Track sync, covered by real component/hook/HTTP tests.

## Remaining limits and handoff

No native app launch, scan against real AppData, vendor sign-in, live-provider
fetch, session capture/swap/removal, actual game startup, or package smoke was
performed. Earlier native smoke was policy-blocked and was not retried/bypassed.
Physical unavailable-drive/access-denied tests inject the conservative contract;
temporary filesystem fault tests do not certify actual drive/ACL/power-loss
behavior. Existing license/release/network warnings remain in README.

Vendor connectors require separate approved designs (Epic next, not shipped
here). General legacy transactions/session recovery, command/URI hardening,
unrelated redaction, Linux scanner name deduplication, dependency advisories,
formatting, reproducible release and every other roadmap row remain unresolved
within their own scopes. Only roadmap row8a is updated by this handoff.
Ignored scratch evidence is retained until controller durable-evidence review.
Controller verification-before-completion owns the final user handoff.

## Exhaustive controller rulings (ledger order)

The following fourteen entries preserve the complete ledger decisions, reasons,
and cost-if-wrong. No ruling is omitted or silently treated as resolved.

1. Ruling: Add a PlatformGameId init property to LibraryGame while retaining the planned constructor fields — the internal legacy key can be legacy:<public ID>, which is not the original platform metadata ID; the approved spec requires existing API/launch metadata preserved — if wrong, additional serialized metadata requires migration adjustment, but dropping it would break compatibility. Task 1 must test original platformGameId serialization independently of internal key; Tasks 3/4 copy it, future provider ingestion preserves validated values.

2. Ruling: Project returns an array but invalid identity must fail safely, so add LibraryProjectionException : InvalidOperationException in the projection service file with a LibraryError Error property (invalid_identity, fixed redacted message) — if wrong, callers need an additive exception adaptation; it avoids silently collapsing identities and does not expose private document data. Task 1 pins the error contract; endpoint translation is deferred to Task 6.

3. Ruling: A physical legacy state file must contain a non-null accounts property and unambiguous valid account IDs; malformed/missing accounts are legacy_state_corrupt, not successful empty catalog, while missing physical file is empty and absent games/mappings keep existing defaults — existing SaveAsync always emits Accounts, and empty-on-malformed could masquerade as account deletion — if wrong, hand-authored historical partial files must be repaired before migration; untouched legacy bytes remain recoverable. Reject null/malformed present containers and duplicate account IDs under existing case-insensitive identity semantics; preserve legal empty non-identity metadata strings.

4. Ruling: Preserve non-null empty/whitespace Game.Name through reader, migration and snapshot validation, not merely empty profile display/platform-user strings — existing Game constructor permits blank titles and spec lines168/211 preserve metadata; display name is never identity — if wrong, blank titles remain visible as they were before, a presentation limitation rather than an ownership/identity change. Null titles remain malformed. Review exposed reader and inherited Task 2 store nonblank-name checks; fix belongs to current Task 3 regression loop and must update both with tests first.

5. Ruling: Task4 may extract the existing LibraryMigration.LegacyKey policy into a small shared internal LibraryLegacyIdentity helper used by both migration and local discovery — two real producers must generate identical opaque game keys, and duplicating the private policy risks data splitting or incorrect merging — if wrong, one small helper adds indirection; no key behavior should change and migration characterization must stay green. This is the only additive file-map refinement; do not generalize provider identity/canonicalization.

6. Ruling: Reconcile an exact same-platform established publicId during local refresh by retaining its existing internal key and attached installation/membership facts, while enriching metadata; do not rewrite provider membership keys based on scanner hints — spec preserves established public identity and scanner evidence is not ownership authority — if wrong, future connector identifier reconciliation remains necessary (already a separately scoped provider project), but existing valid libraries stay refreshable. Never merge by title/across platforms; distinct occupied-key identity conflicts must fail safely rather than collapse records. This is a bounded correction inside approved Task4, not a new provider architecture.

7. Ruling: A provider timeout finalizes the logical operation safely and requests cancellation, but its physical global slot and binding exclusion remain held until the underlying task is drained/observed; retry while draining returns typed sync_draining, and ILibraryProvider explicitly requires prompt cancellation cooperation — arbitrary managed tasks cannot be forcibly stopped, and releasing capacity would violate physical concurrency/single-flight limits — if wrong, a forever non-cooperative provider can delay disposal indefinitely; this contract-violation limitation must be documented rather than claiming bounded shutdown certification. No production providers exist yet; future connectors must prove cancellation. Test controlled non-cooperation for visible deadline, held limits, late faults/no commit and shutdown drain after release. No process-isolation expansion. Workers never acquire administrative gate; store transaction is sole commit/invalidation boundary. Task6 maps sync_draining safely as a conflict.

8. Ruling: Task8 may expose the existing unused GameDetailsModal.onMapAccount callback as a bounded same-platform launch-preference section for unverified knownInstalled/CanPlay games, explicitly not ownership, without claiming a currently saved preference or adding a read DTO/endpoint - spec316..324 requires preferences available/labeled and existing callback/legacy endpoint already supplies write flow - if wrong, one visible preference control needs UX rework; membership and stored schema remain unchanged. Regression-first new behavior required. Controller focused read confirmed callback previously unused and DTO has no preference-read field.

9. Ruling: Include only AccountsManagerModal accountGames predicate/import and real DialogPresentation count regression in Task8 despite omitted file-map entry - reachable modal still has associatedID/same-platformempty fallback at357..360, contradicting spec strict account counts and corrected sidebar - if wrong, one narrow UI count formula must be reverted/reworked, no account capture/delete/swap flow changes. Main focused source confirmed actual fallback; regression-first and rerun fullmatrix/newmatchingbundle required.

10. Ruling: Include a bounded GameLibrary toast-resource ownership correction in current UI task, in a separate focused commit from firstsyncguard, preserving4500ms duration while clearing superseded/unmounted timers with deterministic regression-first tests - full-suite exposed actual lifecycle leak within approved reliability scope - if wrong, one toast replacement/timing behavior needs rework; no ownership/API/native workflow changes. Scoped independent review must verify both fixes, full matrix repeated after lastfix.

11. Ruling: Address allsixfinalreviewfindings in oneworker with independentlyfocusedregression-firstcommits, includingfourboundedMinors directlyaffectingapprovedfoundationreliability ratherthan deferringthem - concrete existingpaths andsmallfixes coveracceptancegaps withoutnewsubsystems - if wrong, narrowstatus/UI/validation corrections canbereworked individually; no unrelatedroadmapremediation.

12. Ruling: Same-key sync reconciliation preserves absent optionalmetadata and keepsvalidatedURI/flagasunit, retainingoldvalidatedactionuntilincomingvalidatednonblankreplacement - preservationcontract andlocaladapterprecedent - if wrong, metadata/actionselectionpolicyneedsboundedrework, no membership/identity/schema change.

13. Ruling: Passive syncing/canSynctrue/notbusy retains explicit tracking via `Track sync` existingPOST/reusedoperation ratherthan disablingastalesourcewithoutrefresh - no implicitpolling and reviewerconfirmedoperationreuse - if wrong, oneUIlabel/affordance needs rework; no duplicateproviderwork/newendpoint.

14. Ruling: Retain eachfinalreviewdeclinedbehavior as explicitlyunresolved/outsidefoundation: productionvendorconnectors belonglaterdesigns; generallegacytransactions/sessionbackupredesign belongroadmap4/5; commandURIhardening/unrelatedredaction belong6b/2b; unchangedLinuxscannername-dedup isnotnewsubsystemidentity; nineadvisories/formatterbelong9a/10a; releasedv0.1.0andwholeoriginalroadmaparenotthisbranch - approvedspec/Task9limits separatetheseprojects andno runtime/vendorsecuritycertificationexists - if wrong, omittedscope mustreceiveitsownapproveddesign/regressions beforeclaimingcompletion, not silentlybe assumedfixed.
