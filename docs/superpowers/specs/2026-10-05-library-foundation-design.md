# Account library foundation: ownership, offline cache, and sync coordination

## Approval stage and intent

Classification: architectural. The user requested each account's own library,
including installed and uninstalled games, supported by local discovery and
online synchronization, not the store catalog. On 2026-10-05 the user approved
the conversational hybrid design and phased delivery. This document is the
first project's written spec, awaiting approval before implementation planning.
Conversational approval is not written-spec or implementation-plan approval.

Use Superpowers throughout. Implementation requires an isolated worktree,
strict TDD for behavioral changes, focused commits, fresh implementers,
independent task review and fix/re-review, and final whole-branch review.
Do not change production code while preparing this spec.

## Delivery boundaries

The overall feature is divided into separately reviewable projects:

1. This foundation: explicit membership evidence, local installation facts,
   durable offline library snapshots, safe sync coordination, and integration
   with the existing library and launch-selection paths.
2. Epic connector: validated authentication, complete account-library import,
   identifier reconciliation, and platform-specific install/launch metadata.
3. EA connector: separately validated authentication and entitlement import,
   including linked-storefront and subscription semantics.
4. Other providers: Steam completeness and Riot account-specific availability
   assessed individually; never populate an account with a global catalog.

Only project 1 is specified for implementation here. It supplies the provider
contract and tests with synthetic providers, but ships no production online
connector, credential acquisition, or sign-in flow. Real Connect/Sync controls
become usable only when the corresponding connector has its own approved spec,
plan, implementation, and verification. Completion of project 1 must not be
described as full Epic/EA/Steam/Riot online support.

This addresses roadmap project 8a and introduces transactional storage only for
the new library file. It does not complete general persistence project 4,
session-operation project 5, API error-redaction project 2b, or launch-command
hardening project 6b. No database/framework replacement, account-backup migration,
unrelated cleanup, GitHub release, or automatic merge is included.

## Repository evidence

Source baseline: `c0c2de3e173683822e872d1e18315db8d00d437f`.

- `src/PenguinLauncher/Services/GameScanner/GameScannerService.cs`:
  `ScanAllAsync` gates scans on launcher installation, turns failures into empty
  lists, replaces `AppState.Games`, inserts launch mappings as owners, assigns
  every non-Steam platform account to its games, and fills unknown Steam owners
  with the active/first account. These are not account ownership proofs.
- `Services/GameScanner/SteamGameScanner.cs`: local app-ticket/history parsing
  produces account associations and uninstalled entries. The parser's comment
  describing signed tickets is not evidence that it validates signatures;
  do not label this data cryptographically verified.
- `Services/GameScanner/EpicGameScanner.cs`: installed manifests and guessed
  printable strings from `OC_*.dat` caches are read; the guessed name-derived
  IDs are not a reliable cross-source identity or complete ownership source.
- `Services/GameScanner/EAGameScanner.cs` and `RiotGameScanner.cs`: discovery
  is installation-oriented, without account-library authentication/import.
- `Models/Game.cs`, `Account.cs`, and `AppState.cs`: installation and associations
  share one model; there is no evidence provenance, snapshot completeness,
  verified online subject, connection generation, or sync health.
- `Services/Storage/JsonStorageService.cs`: returns shared mutable state and
  writes it directly. Its individual Load/Save locks are not a transaction.
- `Services/AccountSwapper/AccountSwapperService.cs`: `GetAllAccountsAsync`
  invokes vendor swappers; EA/Epic discovery can save accounts and capture
  session files. Library reads must not invoke this as passive discovery.
- `Services/LaunchManager/LaunchManagerService.cs`: both launch resolution and
  preflight read legacy games and associations. Updating only visible filters
  would leave automatic account targeting based on the old assumptions.
- `Endpoints/GameEndpoints.cs`: existing game reads/scans return a game array.
  `Endpoints/AccountEndpoints.cs` stores launch mappings separately.
- `src/penguinlauncher-ui/src/components/GameLibrary.tsx`: account counts and
  account filtering include same-platform games with empty associations.
  `hooks/useGames.ts` and `api/client.ts` own existing refresh transport/state.

## Chosen approach

Keep the current scanners, UI components, HTTP boundary, and launcher protocols.
Introduce a small library subsystem between discovery/providers and consumers.
Separate three concepts: account membership evidence, machine installation
observations, and user launch preferences. Compose a game view from those facts.

Local-only discovery cannot promise a complete library. Online-only discovery
cannot provide reliable offline use. The selected hybrid approach retains the
last successfully committed account snapshot independently of local scans.
Do not query a storefront catalog to manufacture library membership. Metadata
lookups are allowed only for game IDs already obtained from discovery or an
account-specific library source, not as an ownership source.

## Domain and identity rules

- A game key is platform plus a provider-defined stable product ID. Product IDs
  are opaque; do not globally lowercase them or equate titles across platforms.
  Each future provider defines canonicalization from its documented/validated
  identifiers. Existing public `Game.Id` values remain stable when a match is
  established. Missing stable IDs remain separate legacy entries; no name-only
  merge, guessed launch identifier, or speculative deduplication.
- A binding links an existing app account to platform plus verified provider
  subject. Display names, caller-supplied IDs, active-session status, and capture
  success do not verify identity. Binding generations distinguish reconnects.
- Membership records contain the game key, app account ID, provider subject
  when available, evidence kind, observation time, and source revision. Evidence
  kinds are `AuthenticatedLibrary`, `LocalLibraryCache`, and `Inferred`.
- `AuthenticatedLibrary` requires an account-scoped provider result whose
  authenticated subject matches the binding. `LocalLibraryCache` requires a
  separately validated provider-specific ownership parser with explicit subject
  and stable game IDs; historical play/install records do not qualify.
- All existing scanner associations and migrated associations are `Inferred`
  in this first project. Existing parsers lack the validation contract needed
  to promote them. Do not discard these hints, but never count them as owners.
  A later provider project can replace them with validated cache/library facts.
- Current library membership includes authenticated or validated local-cache
  evidence, with its freshness displayed. It is a past observation, not a
  promise that a license remains usable while offline. Subscription/trial/family
  access must eventually retain its distinct kind; never label all access as
  permanently purchased ownership.
- Installation facts contain game key, path/launch metadata, observation time,
  and `Installed`, `NotInstalled`, or `Unknown` status. Installation is shared
  machine state, never an entitlement of every saved account.
- `GameAccountMappings` remain launch preferences, not memberships. Do not
  insert a mapped account into the game's owning accounts.

## Components and flow

Use a focused `Services/Library` boundary with immutable records/DTOs in
`Models/Library` and testable interfaces at filesystem/provider boundaries:

1. `LibrarySnapshotStore` owns versioned library data, atomic updates, migration,
   and recovery. Consumers receive detached immutable snapshots.
2. `LocalLibraryDiscovery` adapts existing scanners into installation observations
   and explicitly inferred hints; it reports complete/partial/unavailable/error
   outcomes rather than treating failures as successful empty scans.
3. `LibraryProjectionService` combines installation facts and memberships into
   the existing game array plus additive evidence/installation-status fields.
4. `ILibraryProvider` declares capabilities and provides account-scoped paged
   results, with authenticated subject, game metadata, and completeness. It
   cannot manipulate vendor processes or sessions through the sync contract.
5. `LibrarySyncCoordinator` stages pages, validates identity/completeness,
   prevents overlapping same-binding work, and commits a complete snapshot.

Use a read-only stored-account catalog to resolve app profiles without invoking
swappers. It returns detached profile data, reports read failures explicitly,
and does not interpret a failed/corrupt legacy-state read as account deletion.

Provider implementations own authentication and credential protection later;
this foundation never accepts vendor passwords, raw bearer tokens, cookies, or
refresh tokens from its HTTP endpoints. No fake production connector is added
to make controls look functional. Test doubles are registered only in tests.

Game reads compose the last committed data without contacting vendors or
calling account capture/discovery. Explicit local rescan updates installation
observations and hints, not online entitlements. Online refresh is separately
requested for a connected account when a real provider exists.

## Local scan and projection semantics

- Retain installed games and previously discovered legacy uninstalled games in
  the All/platform views, marking unknown ownership explicitly. Account views
  and their counts contain only eligible membership records for that account.
  Remove the same-platform/empty-association UI fallback and backend blanket
  association. Some existing account counts will intentionally decrease.
- `associatedAccountIds` becomes a projection of eligible memberships only.
  Add membership provenance/freshness and installation status to the game DTO;
  keep existing fields and the array response shape for compatibility.
- Existing ID/metadata/path fallback behavior stays intact except guessed
  identity must not merge unrelated games or create claimed owners. Multi-account
  membership gives one same-platform game card with precisely those owners.
- A successfully discovered existing install path is positive installation
  evidence. A skipped launcher, unavailable drive, access error, or malformed
  discovery is not proof of uninstallation. Retain prior observations and show
  stale/unknown status instead of claiming the game is currently installed.
- Mark `NotInstalled` only from a complete successful scan covering the relevant
  installation location, or a successful path check on an available filesystem
  that establishes absence. A legacy scanner's swallowed errors cannot establish
  completeness; adapt its outcome reporting narrowly where necessary.
- `isInstalled` is true only for `Installed`; `Unknown` has a separate visible
  status and must not be labeled Ready to install. Installed/uninstalled filters
  include only their matching known states; All still includes Unknown entries.
- A complete local scan can remove stale installation facts, never membership
  snapshots. A complete online snapshot can remove that binding's old membership,
  never another account's membership or machine installation facts.
- Local rescan and `--scan-only` remain local and never trigger online sign-in,
  sync, account capture, launcher shutdown, or account switching.

## Offline storage, migration, and recovery

Store the subsystem under `%APPDATA%/PenguinLauncher/library/library-v1.json`,
containing schema version, document revision, migration marker, installation
observations, legacy hints, account bindings/generations, membership snapshots,
and last-attempt/last-success summaries. Include no authentication secrets or
raw vendor responses. Paths are internally fixed, not derived from account IDs.
The store's root is injectable for temporary-directory tests.

All mutations use one transaction boundary: acquire an in-process lock and an
exclusive cross-process lock file, read the latest revision, validate the update,
write a unique temporary file in the same directory, flush it, then atomically
replace the primary while preserving a last-valid backup. A lock timeout returns
a safe error. Do not update in-memory committed state or report success until
durable replacement succeeds. Different account updates must not lose each other.

Startup validates schema and invariants; recover from the last-valid backup if
the primary is corrupt and expose a recovery warning. If neither is valid,
leave them intact and fail closed for membership instead of silently replacing
the files with an empty library. Unsupported newer schemas are not overwritten.
Interrupted staging files are not library snapshots and are never imported.

On first successful migration, read a detached copy of legacy `state.json`:
retain game metadata/install observations and associations as inferred hints,
not verified owners. Legacy installation flags are historical observations;
revalidate paths before labeling them current installations. Persist the
migration marker with the new snapshot.
Leave the legacy file, accounts, preferences, session backups, and metadata caches
untouched. Migration is idempotent and never imports an older binary's later
blanket associations as trusted membership.

Do not write projected games back to `AppState.Games`; old Load/Save races must
not overwrite new library records. The scanner, game endpoints, and launch
lookup use the new projection. Existing account/preferences writes remain in
the old store; fixing their wider concurrency is outside this project. Bindings
whose app accounts no longer exist are excluded from projection and refresh;
account deletion invalidates associated coordinator work without deleting game
installations or unrelated account data.

The existing account-deletion workflow must invalidate/cancel the binding before
removing the profile, using the coordinator/store generation boundary. If profile
deletion then fails, keep refresh disabled and report that outcome; do not
silently re-enable obsolete work. Check account existence again during commit.
This is a targeted lifecycle integration, not a session-backup deletion redesign.

## Sync and connection lifecycle contract

- At most one sync operates per binding; repeated requests reuse its operation
  ID. At most two bindings sync concurrently. Work is lifecycle-owned and
  cancellable, not an unobserved fire-and-forget task.
- The coordinator captures binding generation and expected subject before work.
  Each page must match the authenticated subject. Reconnect, disconnect, and
  account deletion invalidate old work; recheck binding/generation and account
  existence inside the commit decision, not only before network requests.
- Stage all pages privately. Reject repeated cursors, malformed records, subject
  mismatch, provider-reported partial results, exhausted retry budgets, and
  conflicting duplicate IDs. Never publish incremental ownership snapshots.
- Bound staged data to 100,000 products per binding and 10 MiB of parsed page
  data per provider call. Exceeding a limit fails safely without truncating and
  committing a falsely complete library; future provider specs can justify
  different limits explicitly.
- A complete explicitly successful empty library can replace an old snapshot.
  An empty error response or incomplete pagination cannot. Complete snapshots
  replace only their binding's membership and preserve other bindings.
- One sync has a two-minute overall deadline; each provider call has a maximum
  30-second deadline. Retry at most twice for transient failures, honoring
  Retry-After within the overall budget. Authentication failure needs reconnect;
  no retry loops for invalid identity or malformed data. Tests use an injectable
  clock/delay rather than real waits.
- Disconnect increments generation, cancels pending work, and prevents future
  refresh. Retain the last committed library for offline viewing, visibly marked
  disconnected/stale; it does not authorize automatic account switching. A
  future connector also deletes its protected credential on disconnect.
- Reconnect to the same subject may retain cached data. A different subject
  must use a different binding and cannot silently inherit the old library or
  overwrite an existing app account's identity. The connector spec defines its
  explicit user account-selection step.
- On restart, unfinished operations become interrupted, not syncing forever.
  Cached data remains visible; no automatic vendor login or sync is attempted.

## API and UI contract

Keep existing game read/scan endpoints and response shape. Add authenticated
library endpoints under `/api/library` using the existing local API boundary:

- `GET /status`: provider capabilities and per-account source/freshness/last
  attempt/last successful sync information, plus safe typed failure codes.
- `GET /accounts`: read-only stored profiles needed by the library UI, using
  the catalog rather than the side-effecting vendor account-discovery path.
- `POST /accounts/{accountId}/sync`: for a connected and supported provider,
  return 202 with operation ID; concurrent duplicates return the same ID.
- `GET /operations/{operationId}`: pending/running/succeeded/failed/cancelled
  status. Unknown IDs return 404; retain only the newest 100 finished operations
  in memory; restart/eviction invalidates operation IDs, not persisted health.
- `POST /accounts/{accountId}/disconnect`: idempotently disable refresh and
  cancel the binding's work while keeping its offline library.

Unknown account IDs return 404. Existing accounts with no provider return 409
`provider_unavailable`; unconnected supported accounts return 409
`connection_required`. No `connect` endpoint or usable login button is shipped
in this project; real provider sign-in is deliberately a later connector task.
New endpoints return redacted typed errors, never `Exception.Message` or vendor
response bodies. Existing API boundary requirements remain unchanged.

Preserve the minimalist dark UI, grid/list, search, sorting, pagination, details,
and installation filters. Add concise account-library source/status messages:
local-only/ownership unverified, cached, syncing, refresh failed, disconnected,
and provider unavailable. Expose last successful sync time. Failed refresh does
not replace rendered cached games with an empty list. An empty account library
explains missing verified membership rather than showing other accounts' games.
Sync is enabled only for connected supported accounts; unavailable providers
have honest explanatory text, not a working-looking placeholder button.

The library hook uses the new passive account read. Explicit existing account
capture/management actions remain available; simply opening the game library
must not cause an automatic session capture through the old account GET path.

The hook must reject stale operation responses after changing accounts or local
API session generation, stop polling on unmount/disconnection/completion, and
preserve existing busy/error accessibility. Vendor credentials never enter React
state, browser storage, frontend logs, or the local API session-token mechanism.

## Launch selection and compatibility

Update game lookup/preflight to use the same projection as the library, not
stale `AppState.Games`. Preserve vendor launch/install protocols and ordinary
known-account launch behavior; do not redesign process management here.

Automatic account selection/conflict candidates require eligible membership
and an existing same-platform app account. Disconnected cached membership is
displayable but cannot silently trigger a swap. Explicit user launch preferences
remain available for existing installed games; label them as preferences, never
ownership. Reject cross-platform/nonexistent targets before swap or launch.
For a verified library entry with known membership, an explicitly selected or
mapped account must also have eligible membership; a launch preference cannot
bypass that check. Unverified installed games can retain an explicitly chosen
same-platform preference without asserting ownership.
For unverified installed games, no automatic owner is invented; launching with
the current vendor session remains available. Unknown installation status must
not initiate an inferred Install action. UI and backend enforce these rules.

A connected library account does not guarantee a captured, restorable launcher
session. Future online-only records need connector-validated install/launch
actions; until one exists, display unavailable action status rather than guessing
an executable/URI or claiming that installation succeeded.

## Required tests and verification

Strict TDD: record a regression test failing for the intended behavior before
its production fix. Existing-behavior characterization may pass immediately and
must not be called red evidence. Use synthetic games/accounts/providers and
injectable temporary storage/filesystem probes. Never use personal session data,
kill launcher/game processes, or launch real games in automated tests.

Acceptance tests must cover:

1. No blanket/active-account fallback, mappings are not proof, unknown installation
   remains visible in All, and strict account filtering/counts agree with backend.
2. Stable identity, same-name different products, one product in two accounts,
   account-specific removal, and no cross-platform merging/targeting.
3. Successful complete pagination, repeated cursors, partial/malformed pages,
   incorrect subject, explicitly empty success, cancellation, deadline/rate limit,
   duplicate sync requests, and different-account concurrent commits.
4. Disconnect/reconnect/deletion during fetch and immediately before commit;
   obsolete results cannot repopulate a disabled binding.
5. Offline startup, stale display, failed refresh retaining games, unknown drive
   status, partial local scan, uninstall without losing membership, and entitlement
   removal without losing an installation.
6. Atomic-write faults at staging/flush/replace, recovery, corrupt/newer schemas,
   lock contention, restart interruption, no secrets in serialization/errors,
   and idempotent migration without modifying legacy/vendor files.
7. Real HTTP route wiring with test services, missing local API authentication,
   capability/unconnected/unknown-account errors, and existing JSON fields.
8. Real React interaction tests for status/actions, account switching, filters,
   refresh failure, polling cleanup, stale local API sessions, and launch selection.

After each major implementation: focused tests, full backend/frontend tests,
UI typecheck/build, Release build, applicable formatter checks, and diff checks.
Final fresh independent whole-branch review specifically checks regressions,
all acceptance criteria, and boundaries before repeating the full suite. Keep
pre-existing failures separate. Apply verification-before-completion to claims.

Existing command matrix (working directories explicitly stated):

- Worktree root: `dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal`
- UI directory: `npm test -- --reporter=dot`
- UI directory: `npm run typecheck`
- UI directory: `npm run build`
- Worktree root: `dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal`
- Worktree root: `dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal`
- Worktree root: `git diff --check`

No configured ESLint command or browser E2E runner exists; do not invent passing
checks. Native Photino/vendor sign-in and live provider compatibility need
separate smoke evidence when connectors are delivered. Fake-provider tests
prove the foundation contract, not real vendor support or license availability.

For this docs-only stage, fresh tests ran against the unchanged source baseline
in the primary checkout using its already-restored dependencies: backend
`dotnet test PenguinLauncher.sln --no-restore --configuration Release --verbosity minimal`
passed 355/355; UI `npm test -- --reporter=dot` passed 169/169. No new product
dependencies were installed in the spec worktree. Before implementation, rerun
the applicable full baseline there after the plan's approval.

## External feasibility evidence and limits

Research used upstream integration source, not live user authentication:

- [Epic account-library integration](https://raw.githubusercontent.com/JosefNemec/PlayniteExtensions/master/source/Libraries/EpicLibrary/Services/EpicAccountClient.cs)
  demonstrates account-subject checking and cursor-based library import in an
  existing integration. It does not certify a supported public API or current
  compatibility; do not copy embedded third-party client credentials.
- [EA integration source](https://raw.githubusercontent.com/Jeshibu/PlayniteExtensions/main/source/EaLibrary/Services/EaWebsite.cs)
  demonstrates website sign-in, an authenticated owned-products query, and
  pagination. Website-derived endpoints/query hashes are changeable and require
  a separate validated connector/authentication design, not an unconditional
  promise of production support.
- [Riot OAuth documentation](https://support-developer.riotgames.com/hc/en-us/articles/22897607341075-OAuth-Client-Documentation)
  requires production approval for official OAuth integration. Account identity
  endpoints do not themselves establish a universal owned-game-library API.

## Written-spec handoff

This is a design, not implementation or a completion report. After approval,
invoke writing-plans for this foundation only, then present the plan and execution
method for approval. Provider connector specs follow separately. Do not claim
the user's full multi-provider feature is complete after only this foundation.
