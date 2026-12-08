# Account-library sync — implementation and verification snapshot

Verification continuation: October 22, 2026 (UTC), against the uncommitted working tree based on `c0c2de3e173683822e872d1e18315db8d00d437f`. Earlier October 21 evidence is retained separately.

**Status: the original lifecycle follow-ups and the approved shared storage/publication boundary are implemented; automated tests/builds pass. The scoped independent OpenAI Codex text-only review passed with no blocking findings. This is not a production-certified release.**

## Implemented scope

- Steam, Epic, and EA `IPlatformLibraryClient` implementations with injected `HttpClient`, account-bound credentials, validated JSON, cancellation, sanitized errors, and synthetic HTTP-handler tests.
- Encrypted account library storage and an account-specific coordinator for link, sync, unlink, status, and profile-deletion cleanup.
- Real library endpoints registered in `Program`, behind the existing local API authentication boundary. Unauthorized-route tests prove sensitive services are not resolved first.
- Synced owned/uninstalled titles overlay the base installation cache without writing authenticated ownership back into that weaker base cache. Shared titles merge their actual owning profiles. Both cached reads and scans use the same overlay that launch validation consumes.
- Linking complete snapshots supersedes weaker ownership for that profile. Persistent protected provenance prevents unlink, profile-ID reuse, or stale ordinary state saves from reviving disproved associations or deleted authorizations.
- Account-manager link/sync controls, credential dialog, status, confirmation-based unlink, secret clearing, and generic error UI. Existing shared-title account selection and profile filtering remain covered by tests.
- Successful library mutations refresh cached games rather than rescanning vendor data. Mutations completing after their dialog closes invalidate surviving views only within the originating bearer session.

## Lifecycle follow-ups addressed

1. **Replace authorization without unlinking.** Linked Steam/Epic/EA profiles expose a password field and **Replace authorization** action through the existing link endpoint. Replacement failure retains the published library, timestamp, credential and ownership. Replacement succeeds only after complete validation/fetch. Failure to load authorization instructions does not hide an already loaded status or disable sync. Unlink confirmation clears and blocks replacement input; account/session/close boundaries retain secret clearing and stale-work protection.
2. **Bound generation storage.** Cleanup runs under the coordinator mutation lock before a new update and after binding publication. Normal successful operations retain only the active encrypted snapshot per profile. Interrupted-publication generations are removed at the next mutation without deleting the last successful published generation, even when that next platform fetch fails. New temporary writes are account-scoped; cleanup also recognizes old bare-GUID temporary names, while preserving other profiles' scoped staging and unrelated files.

The user's continuation authorized the focused pass. Independent review reproduced further lifecycle defects, which now have regression coverage: an observed profile identity/platform mismatch durably revokes its old generation before stale ordinary state can restore it; and a committed unlink/profile removal remains successful if a locked obsolete file requires deferred cleanup. Observed mismatches are serialized, reload the current profile identity and recheck the observed generation before revoking, and finish critical revocation despite request cancellation. A stale account view cannot revoke a freshly authorized replacement identity. Reopened dialogs subscribe to same-session library revisions so detached link/unlink completion updates their own controls, not just their parent views. This does not add transactional hooks to every external edit of `state.json` or claim cross-process serialization.

Ownership projection retries the complete overlay if the coordinator's publication revision changes while it reads. Publication, revocation and rollback each advance that revision. A deterministic overlap test pauses a decrypted snapshot, completes unlink, then resumes projection and verifies the revoked game is not returned. Failed authorization/fetch and request cancellation also reconcile the current saved identity under the mutation semaphore before propagating failure, so an identity change during a failed request cannot leave its old generation available for stale-state replay. Same-identity failures still retain the prior library.

Status reads now use the same revision retry boundary: a sync publishing and pruning between a reader's old binding and snapshot cannot falsely report the profile as unlinked. Both status and ownership reads fence their final publication/identity revision check with the shared state gate, waiting for the writer's pointer update and revision increment to finish. Controlled tests pause after binding and snapshot decryption and verify the completed sync's status is returned. Readers do not hold the state gate while entering coordinator mutations.

One earlier proposed protocol change was rejected on primary-source evidence: Epic's absent terminal `nextCursor` is valid under the upstream protocol, so requiring explicit `null` would incorrectly reject valid responses.

## Shared identity/publication boundary

The user approved a storage/coordinator refactor after review showed that another unsynchronized identity check could not prevent ordinary state saves racing protected publication. `JsonStorageService` now supplies the common exclusion boundary: identity observations on load/save revoke protected bindings before accepting changed ordinary state; per-profile versions record identity changes even if a visible identifier later changes back. Known transitions revoke even when the prior encrypted generation is missing or unreadable.

Library updates capture the account identity/version under that boundary, perform network fetch and encrypted staging outside it, then atomically revalidate the version and publish the protected pointer while holding it. Pending work is rejected for A→B→A transitions. The production DI constructor receives protected storage before a coordinator is resolved; explicit synthetic roots remain supported. Failed removal restores an older binding only if the captured profile version is unchanged.

Protected housekeeping uses the same state gate without rereading ordinary state, so a locked `state.json` cannot make a committed sync/unlink/removal appear to fail. Lock order is coordinator mutation → state gate; state observers never acquire the coordinator semaphore. Projection also checks storage identity revisions, not just coordinator publications.

Deterministic tests pause snapshot staging, change and restore profile identity, and verify publication is rejected; pause pointer publication and verify an ordinary identity save waits; lock ordinary state after publication begins and verify committed results remain successful; and replay restored ciphertext after a missing-generation identity transition. The original explicit-directory constructor and same-identity case-variant duplicates remain compatible; conflicting duplicate identities fail closed.

Initial observation after restart also reconciles the hashed protected-file inventory against ordinary state. Profiles missing from the first observed state are durably revoked before that state is accepted, including legacy snapshots without active-pointer files. Retained profiles are left linked; a later stale ordinary save cannot revive an absent profile's old authorization. Regression tests exercise both protected layouts and a retained second profile without any real credentials.

This is a single-process shared-storage boundary, not cross-process locking, a journaled transaction over all files, or interception of arbitrary external file edits never observed by the app. In-memory identity versions need not survive restart because pending network operations do not resume; protected revocation markers do survive stale ordinary-state replay.

## How linking currently works

Open **Accounts**, choose the appropriate saved profile, then **Link library**. Link each profile separately. A profile needs its canonical platform identifier; a display name, install directory, or active launcher session does not substitute for that identifier.

For an already linked profile, enter fresh authorization and choose **Replace authorization**; do not unlink first. This is particularly important for EA's expiring website tokens. A failed replacement leaves the prior successful library usable.

| Platform | Profile identity | Authorization | Important constraint |
| --- | --- | --- | --- |
| Steam | Canonical public individual SteamID64 | Steam Web API key | API key access is not proof of control of the selected Steam account. Game details must be visible to the API. |
| Epic | 32-hex-character Epic account ID | Short-lived browser authorization code | Exchanged and verified against that exact account; refresh tokens are used when provided and expiry is known. |
| EA | Numeric EA nucleus PID | Short-lived EA **website** bearer token | Advanced manual browser-network extraction, not automated EA launcher login; no automatic token refresh. |

Enter authorizations only in the app's password field, never in chat or project files. External authorization links require HTTPS and an exact appropriate platform hostname, with no userinfo or nonstandard port. Inputs clear before awaiting a mutation, on context changes, and on unmount.

EA's current browser instructions deliberately use the EA website login and its Juno GraphQL request header. They do not claim a nonexistent public authorization-code integration or request a password/cookie. Live browser, account, launcher-session, and Photino external-link behavior have not been tested.

**Unlink library is not platform logout.** It commits a revoked binding before trying to delete that account's credential/snapshot and temporary files. A protected, credential-free provenance/tombstone remains so weaker old ownership cannot return. If filesystem locks/permissions prevent deletion, revocation still succeeds and later mutations for the account retry cleanup; inaccessible encrypted files may remain until that succeeds. The actual vendor session is not changed.

## API contract

All routes use the existing bearer-session/Host/Origin boundary. New library route errors do not forward vendor error bodies or arbitrary exception messages.

| Method | Route | Result |
| --- | --- | --- |
| GET | `/api/libraries/status` | Public `LibraryStatus[]` |
| GET | `/api/libraries/{accountId}/link-info` | Public authorization URL/label/instructions |
| POST | `/api/libraries/{accountId}/link` | Body `{ credential: string }`; public status after verification and complete fetch |
| POST | `/api/libraries/{accountId}/sync` | Public status after successful fetch/publication |
| DELETE | `/api/libraries/{accountId}/link` | `{ success: true }` after unlink |

Profiles are resolved from saved application state, not by calling real vendor enumeration during a library mutation. Unsupported platforms have no sync controls. Malformed requests can return 400; controlled library errors return 422; unexpected operation errors return a generic 502. No credential bundle is returned by these endpoints.

## Protection and consistency

Production Windows storage is below the application's existing AppData directory, in `PenguinLauncher/library-sync`: a DPAPI-protected key ring in `keys` and encrypted account files in `accounts`. Account filenames are SHA-256-derived, not raw user-controlled paths. Protection purposes bind ciphertext to the profile ID; the payload also binds platform and platform-user identity.

The entire credential plus snapshot is protected, including game names. There is no plaintext API-key/access-token/refresh-token field in `state.json`. Credential diagnostic strings are redacted. Provider clients share a directly registered HTTP client with redirects disabled, a 30-second request timeout, and a 16 MiB response buffer limit; no `IHttpClientFactory` credential-URL logging pipeline is introduced.

Non-Windows production credential writes fail closed rather than creating unencrypted key files. Synthetic tests use explicit temporary roots and ephemeral protection. A Windows-specific test also recreates a DPAPI-backed provider, reads the saved credential, and verifies the key XML contains encrypted key material rather than an exposed master key.

A generation contains credentials and its complete library together. Publication order is:

1. Capture the saved profile identity/version under the shared state boundary.
2. Verify authorization/account identity and fetch/validate all required pages.
3. Atomically write a new encrypted generation.
4. Under the shared state boundary, reject changed identity/version and atomically publish the protected pointer to that generation.
5. Prune superseded generations and abandoned temporary writes while preserving the active file. Recover interrupted writes before the next update.

Without an identity change, interruption before step 4 keeps the previous published generation usable, demonstrated by restart-style and injected-publication-failure tests. Failed platform fetches never replace the prior successful snapshot; identity changes still revoke old authorization. Housekeeping I/O failures after publication do not falsely report a failed sync or unlink; cleanup is best effort and retried. Mutations are serialized within this service instance; this is not a claim of application-wide transactional state or cross-process vendor-operation serialization.

Unlink/deletion revoke the pointer first. Credential cleanup after successful profile removal does not depend on the caller's cancellation token. Provenance is stored separately from legacy mutable `state.json`, so an unrelated stale state save cannot undo revocation. This is not protection against malware running as the same Windows user, nor secure erasure of arbitrary filesystem backups.

## Provider and ownership semantics

- **Steam:** reads the selected account's `GetOwnedGames` using app info and played free games. Missing/private/malformed inventories are not accepted as empty. Explicit zero is valid; counts must match the complete response and duplicate app IDs are rejected. This API is not an exhaustive family-sharing/license-verification service and may omit unplayed free titles.
- **Epic:** verifies OAuth identity, follows library cursors, and resolves real catalog metadata. Uses actual app/namespace/catalog IDs, not printable binary-cache title guesses. Filters engine/plugins/digital extras and nonlaunchable child items using upstream categories. A missing terminal cursor is valid; malformed roots/metadata and cursor loops fail.
- **EA:** verifies `data.me.id` on every Juno owned-products page; requests PC full-game entitlements, follows `next`, rejects malformed/error responses, and distinguishes `Owned`, `Subscription`, and other explicit `Entitled` access internally. Legacy-offer metadata supplies content-ID aliases for installation matching; title/folder guesses are not used to invent authenticated identities.
- For **linked profiles**, complete authenticated snapshots are authoritative for library membership. Unlinked profiles retain the existing limited local/manual discovery behavior; do not claim complete authenticated libraries before linking. Local Steam inference and legacy Epic cache hints are not proof of a current entitlement.
- Snapshot timestamps describe the last successful fetch, not a promise that an expired subscription, removed license, or actual launcher session can launch a title now. No real vendor sign-in/swap/logout/launch was exercised.

## Primary protocol evidence

Public-source retrieval was read-only. No real profile/state/session/credential files were used.

- Steam `IPlayerService` documentation: https://partner.steamgames.com/doc/webapi/IPlayerService
- Legendary OAuth and library pagination, pinned commit `42f6bdeadde3a9526dc8eb713763476999ac217b`: https://github.com/derrod/legendary/blob/42f6bdeadde3a9526dc8eb713763476999ac217b/legendary/api/egs.py
- Playnite Epic account client and game filters, pinned commit `886468f65724e6fd104f3a09847a17ba57cfb430`: https://github.com/JosefNemec/PlayniteExtensions/tree/886468f65724e6fd104f3a09847a17ba57cfb430/source/Libraries/EpicLibrary
- EA website auth/Juno query, pinned commit `f4018a05819fff00b1d7c96be50a940aefabaa37`: https://github.com/Jeshibu/PlayniteExtensions/blob/f4018a05819fff00b1d7c96be50a940aefabaa37/source/EaLibrary/Services/EaWebsite.cs
- EA response models and ownership classifiers in the same commit: `source/EaLibrary/Models/getPreloadedOwnedGames.cs` and `source/EaLibrary/EaLibraryDataGatherer.cs`.
- ASP.NET Core protection configuration: https://learn.microsoft.com/en-us/aspnet/core/security/data-protection/configuration/overview?view=aspnetcore-10.0

Epic's embedded launcher client ID/key are **published protocol client constants**, not private user credentials. Their availability is not a guarantee of official third-party support, permanence, or live compatibility. EA's persisted query hash and both platforms' private-service contracts can change.

## Executed verification

| Check | Result |
| --- | --- |
| `dotnet test PenguinLauncher.sln --no-restore` | **497 passed**, 0 failed/skipped |
| `dotnet build PenguinLauncher.sln -c Release --no-restore` | Passed; **0 warnings, 0 errors** |
| Release publish to isolated scratch output | Passed; `PenguinLauncher.exe` produced and published HTML/JS/CSS match the rebuilt UI byte-for-byte; no native launch performed |
| Frontend `npm test` | **239 passed** in 12 files |
| `npm run typecheck` | Passed, both production and test TypeScript configurations |
| `npm run build` | Passed; generated backend `wwwroot` deliberately rebuilt |
| `git diff --check` | Passed after generated HTML line-ending normalization |
| Targeted formatter (explicit filenames) | Passed for LibraryStore, JsonStorageService, LibrarySyncService, LibraryLifecycleTests, LibrarySyncServiceTests, LibraryTransactionTests and LibraryEndpoints |
| Independent OpenAI Codex text-only review | **Passed**, no blocking findings in 26 complete supplied files and 2 integration diffs; all 28 reviewed source hashes match the saved manifest. Verdict: `review-read-consistency-final.json` |
| `npm audit --json --fetch-retries=0 --fetch-timeout=30000` | Fresh query completed, exit 1: **13 affected-package entries** (4 moderate, 7 high, 2 critical). Earlier registry timeouts are retained as historical evidence. No dependency remediation applied |
| NuGet transitive vulnerability query | No vulnerable package entries reported by the configured source |
| Full-repository formatter | Exit 2; 162 whitespace diagnostics across Program, LaunchManager, EaLibraryClient and ProfileLaunchTests; no clean whole-repository formatter claim |

The generated HTML's CRLF artifacts were normalized as a build-output-only step. Backend build/publish followed the UI rebuild. For this Web SDK project, the ordinary build directory does not contain `wwwroot`; asset validation uses the actual publish output, not a manually populated build directory. The published executable and three required web files have saved hashes. The working source has not been committed or pushed.

Coverage includes identity mismatch, invalid/private/partial inventories, pagination loops, token refresh, encrypted round trips, profile-purpose ciphertext swapping, cancellation, sync failure retention, account identity changes, mutation serialization, stale state replay, interrupted generation publication, protected-route ordering, shared/installed/uninstalled merge, secret clearing, safe authorization URLs, session replacement, and detached dialog completion.

Durable execution evidence and current-source hashes are saved under `docs/project-knowledge/verification/library-sync/`; the October 22 continuation uses its `followups/` subdirectory. The current summary records 48 changed/untracked source/test hashes; 28 belong to the independently reviewed subset. Earlier follow-up evidence is preserved in `followups/before-startup-snapshot/`, and the original October 21 evidence remains in the parent directory. These supplement rather than rewrite the original 239-file historical coverage claim. No native Photino smoke test, real socket/vendor-session operation, real-account entitlement check, live external-link test, or security certification was performed. Original wider roadmap limitations remain applicable.
