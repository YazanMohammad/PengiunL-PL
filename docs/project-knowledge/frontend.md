# Frontend reference — complete assigned-file study

## Scope, provenance, and inspection limits

Repository: `C:/Users/Yzn/Desktop/project/PengiunL-PL`; assigned manifest group: `frontend`; manifest HEAD: `c0c2de3e173683822e872d1e18315db8d00d437f`. All 48 assigned file hashes were recomputed and matched the inventory. All 45 non-lock/non-minified files were read in full with line numbers, including all handwritten components, primitives, tests and configuration plus the generated HTML shell (4,918 lines; 223,172 bytes). The complete package-lock JSON was parsed and every package entry/metadata/dependency edge examined structurally. The two minified assets were inspected as generated artifacts by full-file hashing, JS syntax checking, license/marker/bootstrap extraction and CSS token/selector analysis—not by claiming line-by-line comprehension of bundled library implementations.

No repository files were changed; no npm commands, package installations, application launches, tests or builds were run. Parent-agent test/build execution is separate. `node --check` on the complete committed JS succeeded (exit 0) under Node `v24.20.0`. No frontend `node_modules` directory was present. `pygount` was not installed and was not installed for this task; inventory-based counts were used instead. No actual credentials or session-backup contents were collected or reproduced. Evidence below is repository-relative `path:line`; the prefix `UI` abbreviates `src/penguinlauncher-ui`, and `WWW` abbreviates `src/PenguinLauncher/wwwroot`.

## Architecture and entry sequence

This is a React 18 SPA, not Next.js: `App` only renders `GameLibrary` (`UI/src/App.tsx:4`). `main.tsx` imports the singleton session, calls `apiSession.initialize()` **before** `createRoot`, then renders `StrictMode > ApiSessionGate > App` (`UI/src/main.tsx:8`). The gate development-entry flag is `import.meta.env.DEV`. The production bundle bootstrap passes `allowDevelopmentEntry:!1` even though its generic gate component still contains development-form strings (`WWW/assets/index-B_76knR7.js:300`). Credentials are passed with HTTP bearer headers, not a Photino message bridge. No router, global state library, query cache, Suspense data boundary or code-split application feature exists in the inspected source.

`ApiSessionGate` accepts children, optional injected session (default singleton), optional `allowDevelopmentEntry=false`. It subscribes via `useSyncExternalStore`; when disconnected it **does not mount children/data effects**, and an invalidation unmounts the data UI. Production offers only a relaunch-native-launcher explanation. Development offers a labeled password input with autocomplete off/spellcheck false, reads its uncontrolled ref on submit, clears the DOM value before calling `connect`, and displays a generic invalid-token alert. No token is rendered as visible text or put in component state (`UI/src/components/ApiSessionGate.tsx:12–45`). Connection is local syntactic validation, not an authenticated-server handshake; initial protected requests discover server rejection.

## Session state machine, persistence and URL scrubbing

Contract: `initialize`, `connect(token):boolean`, `getCredential():string|null`, stable `getSnapshot():{connected,generation}`, `subscribe(listener):unsubscribe`, `invalidate(generation)` (`UI/src/api/session.ts:1–14`). Initial closure state is uninitialized, no credential, frozen `{connected:false,generation:0}`. Credential remains separate from public snapshots. Each transition writes/removes the **single owned sessionStorage key** `penguin.api.session`, then creates a new frozen snapshot with generation incremented and synchronously notifies Set listeners. Storage failures are swallowed, preserving in-memory operation and avoiding credential-bearing exception propagation; no cookies/localStorage/unrelated keys are modified (`UI/src/api/session.ts:16–42`).

Canonical tokens are exactly 43 unpadded base64url characters representing 32 bytes, with the final character restricted to `AEIMQUYcgkosw048` to enforce zero padding bits. No trimming, value URL decoding, padding repair or partial-match acceptance occurs (`UI/src/api/session.ts:18`). A standalone Node probe confirmed canonical synthetic input accepts, while appended newline, carriage return, CRLF and space reject; this was not execution of the application tests.

Initialization is idempotent. It splits the hash on `&`, recognizes session keys by decoded key equality; on decode failure it also flags raw keys beginning `penguin-session`. If any session fragment is recognized, it first calls `history.replaceState(null,'',pathname+search)`, removing the **entire hash**, including unrelated fragment entries. Then only one fragment with literal `penguin-session=` spelling and canonical raw value connects. Duplicate, encoded-key-only, malformed, percent-encoded-value or empty credential fragments transition to disconnected and remove previous owned storage; they never fall back to an older stored credential. If URL scrubbing throws, a permanent closure latch blocks further connects for that session instance, disconnects and attempts storage removal. With no recognized fragment, unrelated hashes remain untouched and canonical storage is restored; invalid storage is removed; absent/unreadable storage leaves initial disconnected snapshot (`UI/src/api/session.ts:45–74`).

`connect` marks initialized and either transitions to the canonical token or disconnects on invalid input/scrub-failure latch. Every successful connect, including same-token reconnect, advances the generation. `invalidate(g)` acts only when `g` equals current generation, so late request rejection cannot clear a replacement session (`UI/src/api/session.ts:76–93`). If storage removal fails, memory disconnects but a reload could still read the stale persisted credential; in-session invalid-fragment handling remains fail-closed. There is no token expiry timer, logout UI, storage-event syncing or automatic refresh-token exchange.

## HTTP transport and complete frontend API contract

`request<T>` uses `/api` plus a relative wrapper route; all normal GETs omit the method option and rely on fetch's GET default. It reads credential and generation synchronously and throws `Authentication required.` **without fetching** when disconnected. Headers are normalized with `Headers`: default Content-Type is application/json even for GET/bodyless calls, a caller Content-Type survives, unrelated caller headers survive, caller Authorization is replaced with current `Bearer` credential. Options are spread but `redirect:'error'` is always forced after them (`UI/src/api/client.ts:4–21`). No retries, timeout, explicit fetch credentials option or built-in AbortController is supplied. Dynamic route IDs/platform values are interpolated without `encodeURIComponent`; callers currently use backend IDs/known platform literals, but the wrapper does not enforce safe path segments.

| Wrapper | Verb and route under `/api` | JSON request | Typed success |
|---|---|---|---|
| getSystemInfo | GET `/system/info` | none | SystemInfo |
| getGames(rescan=false) | GET `/games?rescan=false` or `true` | none | Game[] |
| scanGames | POST `/games/scan` | no body | Game[] |
| getAccounts | GET `/accounts` | none | Account[] |
| getAccountsByPlatform | GET `/accounts/{platform}` | none | Account[] |
| mapGameToAccount | POST `/accounts/map` | gameId, accountId | void (empty body actually yields `{}`) |
| swapAccount | POST `/accounts/swap` | accountId | success, account |
| addAccount | POST `/accounts/add` | displayName, platform, optional platformUserId | Account |
| removeAccount | DELETE `/accounts/{accountId}` | none | success, message |
| captureActiveSession | POST `/accounts/capture` | platform, optional displayName | Account |
| logoutPlatform | POST `/accounts/logout/{platform}` | no body | success, message |
| renameAccount | POST `/accounts/rename` | accountId, newDisplayName | Account |
| preflight | GET `/launch/preflight/{gameId}` | none | hasConflict, optional conflict |
| launch | POST `/launch` | gameId, optional accountId | success, message, accountSwapped |

All wrappers and signatures: `UI/src/api/client.ts:59–127`. JSON.stringify omits undefined optional properties. These are the **client-declared** types, not proof of all backend validation/status behavior; backend routes are assigned to another study group.

On 401, request invalidates its captured generation, ignores server body and rejects generic auth-required, without retry. After receiving a non-401 response and again after asynchronous error/success body parsing, it verifies current connected state and generation; stale response data cannot be returned to a new session. A stale 401 still rejects its old request but cannot invalidate the new session. 403 uses normal error reporting and preserves session. Other non-OK replies prioritize JSON `detail`, then `error`, then `message`, then a JSON string or serialized JSON. Empty message falls back to `Server error (status: statusText or Operation failed)`. The attempted text fallback after a failed `response.json()` may fail because native Response already consumed the body; plain-text/malformed-JSON errors can therefore become the generic status error. Error values are assumed string-like (`trim`) without schema validation. Success is read as text: empty/whitespace bodies return `{}` cast to T; JSON text parses; non-JSON text returns raw string cast to T. No runtime shape validation occurs (`UI/src/api/client.ts:23–56`). Network/redirect errors propagate without session invalidation.

### DTO vocabulary

`Platform` = Steam | Riot | Epic | EA | LinuxNative. Game has string id/name/platform/installPath/platformGameId, nullable launchUri/coverImageUrl/backgroundImageUrl, associatedAccountIds:string[], isInstalled:boolean. Account has id/displayName/platform/platformUserId/isActive, nullable sessionBackupPath/lastLogin. LaunchRequest has gameId and optional accountId. ConflictInfo has gameId/gameName/availableAccounts. SystemInfo has os/isWindows/isLinux/machineName/framework/architecture. ViewMode = grid|list; density = compact|standard|spacious; sort = name-asc|name-desc|platform; installation filter = all|installed|uninstalled (`UI/src/types/index.ts:1–60`). Backup paths and lastLogin exist in client data types but are not displayed by the inspected account rows; backgroundImageUrl is preserved during dedupe but not used for active artwork.

## Data hook and error handling

`useGames` owns games=[], accounts=[], systemInfo=null, loading=true, error=null, swappingAccountId=null (`UI/src/hooks/useGames.ts:5–11`). Mount effect independently starts games, accounts and system requests; these are parallel calls rather than an awaited waterfall. React StrictMode can perform duplicate effect-driven GET sets in development: there is no cancellation/deduplication guard (`:71–75`).

- `fetchGames(rescan=false)` clears error, sets loading, replaces games on success, stores actual Error.message/fallback on failure and always clears loading; cached games remain on failure (`:13–24`).
- Account/system fetch failure is swallowed, retaining prior state; account fetching is treated optional (`:26–42`).
- `rescan` calls POST scan, replaces games, then awaits account refresh. It does **not clear old error** at entry or on success, so a recovered scan can leave an old alert visible (`:44–55`).
- `hotSwap(id)` sets one pending id, awaits swap and account refresh, returns true if these calls do not throw, or stores hook error and returns false. It does not inspect returned `success`; finally clears pending id (`:57–69`).
- Returned `refetch` is fetchGames and is not consumed by GameLibrary. Hook has no stale-request sequencing, request abort, unmount guard, polling or optimistic cache. Concurrent scans can race and one operation can clear the shared loading flag while another is pending.

## Library state, deduplication, filters, defaults and pagination

`GameLibrary` coordinates the hook and all children. Defaults: empty search, All platform, All account, all install states, grid view, standard density, name ascending, visibleLimit 80; conflict/detailedGame/launchingGameId/toast null; manager closed. All preferences are in React memory, with **no storage persistence** (`UI/src/components/GameLibrary.tsx:16–44`). Search/platform/account/install/sort changes reset limit to 80; view/density do not (`:46–49`).

Deduplication is by **case-sensitive exact game.id** in insertion-order Map. First record owns name/platform/platformGameId; subsequent records OR installed status, choose first truthy installPath/launchUri/artwork and union account IDs with case-sensitive Set. It makes shallow record copies and does not mutate input games (`:51–75`). Overall installed/uninstalled/platform counts derive from all unique games, not current filters (`:77–88`). Per-account counts use case-insensitive association IDs **or** unassociated games of matching platform; computed O(accounts × games) (`:90–100`). Selected account lookup is case-insensitive (`:102–106`).

Filter order: exact platform, selected account using case-insensitive explicit association or unassociated same-platform fallback, installed boolean, case-insensitive substring search of name/platformGameId/installPath. Search only checks `searchQuery.trim()` for emptiness but uses the **untrimmed** lowercase query, so surrounding whitespace affects a nonempty search. Sort uses localeCompare on name asc/desc or platform only; platform ties have no explicit secondary comparator. Display is filtered slice 0..limit (`:108–155`). **Defect candidate:** filteredGames memo reads `accounts` to resolve selected-account fallback but omits accounts from its dependency array (`:119–123,153`); account refresh can leave account-filter results stale until another dependency changes.

Pagination is client-side incremental rendering, not server pages or virtualization: initially 80, Load More adds 100, Show All sets filtered count (`:455–481`). Counts are total filtered, even when only first 80 render. Density responsive grids: compact 1 / sm2 / lg4 / xl5 / 2xl6 with gap4; standard 1 / sm2 / lg3 / 2xl4 with gap6; spacious 1 / lg2 / 2xl3 with gap8 (`:272–282`). Main scroll region is independent of fixed-screen shell; sidebar becomes top bounded region on small screens. Large Show All retains all DOM items; no empirical FPS measurements support the source's “Smooth 60FPS” comment.

Platform-sidebar selection sets that platform **and clears account filter**; choosing an account does not clear the current platform, so filters can intersect into empty results. Clearing account retains platform. Manager View in Library selects account, explicitly sets platform All, and closes manager (`UI/src/components/Sidebar.tsx:57–78`; `UI/src/components/GameLibrary.tsx:505–509`). No automatic cleanup of a removed selected account id exists: selection can remain a missing account and produce confusing/empty results. Empty state customizes search/account/platform guidance. Initial loading placeholder appears only when loading and raw games length is zero; cached games remain visible during rescan. Hook error is role alert. Main count/loading/empty surfaces are status announcements (`GameLibrary.tsx:322–417`).

## Launch, install and account selection behavior

1. `handlePlay(game,explicitAccountId?)` calculates **explicitly associated** owning accounts (case-insensitive ids, without unowned same-platform fallback).
2. If no explicit id, All account filter, and more than one explicit owner, it opens conflict modal **before any preflight/launch** (`GameLibrary.tsx:164–178`).
3. Otherwise sets global launching id; target is explicit account then selected account filter. It shows preparing toast. Only when there is no target does it call GET preflight. Server conflict opens selector and returns; finally clears global launching id (`:180–199,217–219`).
4. POST launch receives gameId plus target if defined. success true gives launched/hot-swapped success toast and fire-and-forget account refresh. success false gives server message/fallback error toast. Exceptions surface Error.message/fallback (`:200–219`).
5. Selecting conflict account snapshots conflict, clears modal, sets pending game id, launches directly with selected account (no further preflight), refreshes on success, and finally clears pending id (`:223–248`). Cancelling selector just clears conflict.

Install is **the same launch callback and POST /launch transport** with a game marked isInstalled=false. There is no frontend download/install endpoint or progress stream: card/list/details change labels/icons to Install, Switch & Install, Preparing, Auto-Install Title while backend decides how official client handles it. A successful uninstalled-title operation still receives “Successfully launched” toast because handlePlay is shared. Selecting single inactive owner changes card/list wording to Switch & Play/Install but does not itself supply that owner's id; it still uses backend preflight/launch auto-targeting when All filter is selected.

Manual account switching calls hook hotSwap and produces profile-active/failure toast (`:250–259`), while hook may separately expose underlying error. Mapping handler calls POST map then rescan and emits success/failure toast (`:261–270`). **Mapping is not actually exposed in GameDetailsModal:** onMapAccount is accepted/destructured but never invoked; no association editor control appears (`GameDetailsModal.tsx:14–29`, full file). Manager refresh calls account refresh plus rescan; rescan itself refreshes accounts, so redundant account GETs may occur (`GameLibrary.tsx:501–504`).

Toasts last 4.5s via uncancelled setTimeout. New toasts can be cleared early by an older timer, and timeouts survive unmount (`:157–161`). Global launching id is not a global launch lock; users can initiate different games concurrently. Card/list buttons maintain independent local launching and stay busy for another 2s after awaited parent callback, even if parent only opened a conflict; delayed timers lack cleanup (`GameCard.tsx:25–35`, `GameListItem.tsx:25–35`). Details uses parent launching comparison and disables all launch actions for that game.

## Component responsibility / props / local state catalogue

| Component | Props / ownership | Behavior and evidence |
|---|---|---|
| App | none, no state | GameLibrary wrapper (`App.tsx:4`) |
| ApiSessionGate | children, injected session?, allowDevelopmentEntry?; invalidEntry + uncontrolled input ref | connection boundary and generic development form (`ApiSessionGate.tsx:6–45`) |
| GameLibrary | none; hook + filter/view/pagination/modal/launch/toast state above | layout/orchestration, counters and callbacks (`GameLibrary.tsx:16–547`) |
| TopBar | all search/view/density/sort callbacks and values, loading/rescan, game/account counts, manager-open, SystemInfo|null; no local state | responsive search/clear; group of pressed grid/list controls; Radix Display menu with menuitemradio/aria-checked for 3 sorts and 3 densities; Accounts name, loading-disabled rescan; os badge (`TopBar.tsx:9–109`) |
| Sidebar | selected platform/account/install values + callbacks; overall/platform/account counts and accounts; no state | named filter/nav regions, aria-pressed buttons, active/standby indicators; LinuxNative is present; hardcoded Photino + .NET 10 footer (`Sidebar.tsx:5–98`) |
| GameCard | game, onPlay/onDetails/onSelect, density, accounts; imgError and launching | artwork aspect 3/4 compact else 4/5, lazy img with initials fallback, neutral platform badge, shared-owner/mismatch labels, separate persistent Play/Install and Details actions (`GameCard.tsx:7–93`) |
| GameListItem | game, callbacks, accounts, isSelected; imgError and launching | row/title/path/status, selected border, lazy/fallback art, separate actions; all metadata is inside details-selection body (`GameListItem.tsx:7–100`) |
| AccountSelectorModal | conflict|null, onSelect(account), onCancel; no local state | null when no conflict; controlled Radix dialog; rows select via mouse and button stops propagation so selection happens once; current active badge and Launch vs Switch & Play (`AccountSelectorModal.tsx:14–104`) |
| GameDetailsModal | game|null, accounts, onClose, onPlay(game,id?), onMapAccount, launching; no local state | metadata/URI selectable, exact-case `includes` associated-account lookup, explicit account launch/install plus auto action; installed/no-profile/multi-profile messaging; onMapAccount unused (`GameDetailsModal.tsx:14–220`) |
| AccountsManagerModal | open/onOpenChange, accounts, optional games=[], Promise onSwapAccount, onRefresh, pending swap id, optional view-library callback | owns tabs/status/busy/nested forms; details below (`AccountsManagerModal.tsx:29–789`) |

Card/list details body has role button, tabIndex 0, descriptive aria-label, Enter/Space handling and focus ring; Play and Details native buttons are **outside** that body, avoiding nested interactive controls. Images carry game-name alt. Account-selector mouse-click rows, in contrast, have no role/tabIndex/keyboard handler; the separate native launch button remains keyboard reachable, so whole-row keyboard parity is missing but choice is not entirely inaccessible. Card/list imgError is not reset if the same mounted game's URL changes. Details cover image has no onError fallback.

## Account manager, forms and mutation feedback

Manager always remains mounted as a GameLibrary child; closing only toggles its controlled root. Local tab/form/status state is not reset on root close. Nested Add/Capture/Rename/Delete dialogs are sibling roots controlled by separate booleans, not gated by manager `open`; closing parent while a child is open does not automatically close that child (`AccountsManagerModal.tsx:50–70,201,520,611,693,749`).

Tabs are plain aria-pressed buttons, **not** Radix Tabs: All, Steam, Epic, EA, Riot; LinuxNative is not offered for add/capture/filter tabs although DTO allows it. All tab can display any supplied account. Group counts derive from accounts; account rows and previews use same case-insensitive explicit-association/unowned-platform fallback as library (first 3 title previews, remaining count, optional View in Library) (`:77–91,253–333,351–434`). Current account switch disabled; only matching pending account id disabled (other mutations/buttons may remain active). Rename/remove icon buttons have account-specific labels; Refresh and Done callbacks preserved (`:438–512`). Logout is immediate action without confirmation, platform-specific busy marker; request success payload is not inspected (`:179–190,317–333`).

- Add: opening chooses active platform tab, or Steam for All. Inputs alias required/autofocus, optional platform user id; platform fieldset with legend and four pressed buttons. Handler rejects whitespace-only name, trims alias/user id, omits empty optional user id, posts, closes on success, clears alias/id and calls onRefresh. Submit disabled during add or empty trimmed name. No maximum length, duplicate-name or user-id format validation (`:93–115,520–606`).
- Capture: same opening platform default; optional custom name trimmed/omitted when blank; no required name. Posts active-session capture, success uses returned account displayName, closes/clears name/refreshes. Failure leaves dialog open and displays server message/fallback (`:117–139,611–688`).
- Rename: opening stores target and existing alias; required/autofocus field; nonempty trim validation; sends target id + trimmed newDisplayName; success closes, clears target/value, refreshes (`:141–159,693–744`).
- Delete: target-specific confirmation says local session backup will be deleted; removal sends selected id; success closes/clears target/refreshes; disabled only while delete (`:161–177,749–786`).

Status lasts 4s via uncancelled timeout and includes optional action. Error banner parent role alert; action-specific formError also role alert for corresponding subdialog. Hidden parent alert does not leak another action's error into current form. Reopening the same action can still show an unexpired old error. Async busyAction is a **single string**, not independent operation state; overlapping actions can overwrite/clear each other's busy tracking. Fields/cancel/dialog-close remain available while pending. Success generally means HTTP request resolved; account swap/delete/logout wrappers' business success booleans are not verified in these handlers. No optimistic account list mutation occurs; parent refresh is fire-and-forget.

## Shared primitives, focus and accessibility

`ui/dialog.tsx` wraps Radix Root with controlled/uncontrolled state and a custom focus context. It captures the active element when an open transition is detected during render, before descendants' autofocus commits. Root defaults modal=true. Content invokes caller onCloseAutoFocus first and honors preventDefault; only unprevented modal closure restores origin. Restoration rejects disconnected/body/disabled/hidden/inert/aria-hidden targets, preserves focus inside a newer open dialog when an underlying layer closes, otherwise chooses origin valid within current top open dialog, then first nonnegative-tabIndex candidate in top dialog/main/body, then parent dialog itself. It checks actual focus after origin.focus (`UI/src/components/ui/dialog.tsx:6–48,74–82`). CSS-hidden elements without the tested attributes are not explicitly excluded from fallback checks. Nonmodal close restoration is delegated to Radix. Radix provides portal/modal/focus-scope/dismissal behavior; application tests exercise Escape and focus restoration, not all physical-browser tab traversal.

Default overlay fixed z50 black/70, no blur. Content fixed centered z50, width calc(100%-2rem), max-w-lg, max-h 88dvh, overflow-y-auto, opaque bg-card border, title/description Radix semantics and built-in X with sr-only Close. Manager specializes width95vw/max-w3xl/flex scroll layout; forms width92vw max-md/sm. Headers reserve right padding for close control (`dialog.tsx:56–159`).

Other primitive details:
- Button native forwarded-ref button, cva variants default/glow (identical flat sage), destructive/outline/secondary/ghost/link/steam/riot; sizes default h9/sm h8/lg h11/icon h9/icon-sm h7. Disabled styling/pointer blocking and focus rings. **asChild is declared and destructured but ignored**, not implemented with Slot (`ui/button.tsx:5–59`). Current TopBar's asChild is on Radix Trigger, which still works with its native Button child; this does not exercise Button's own asChild.
- Badge native div, cva default/secondary/destructive/outline/active plus five platform variants. All platform variants use same neutral surface; active uses emerald accent (`ui/badge.tsx:5–47`).
- Input forwarded native input with neutral background/border, placeholder/focus/disabled/file control styling; labels supplied by consumers (`ui/input.tsx:4–24`).
- Dropdown exports Root/Trigger/Group/Portal/Sub/RadioGroup aliases and forwarded styled SubTrigger/SubContent/Content/Item/Separator. Content portal, sideOffset4, bounded available-height vertical scroll; Item supports inset, focus and disabled styles. TopBar manually assigns menuitemradio and aria-checked to Item rather than exported radio-item primitive (`ui/dropdown-menu.tsx:6–116`).
- Tabs forwarded Radix List/Trigger/Content with neutral surfaces and active/focus styling; manager does not use it (`ui/tabs.tsx:5–52`).
- Tooltip aliases Provider/Root/Trigger; content forwarded without its own explicit Portal, sideOffset4, max width min20rem/viewport-2rem, break words/neutral surface (`ui/tooltip.tsx:5–27`).
- Card/Header/Title/Description/Content/Footer forwarded native wrappers. Legacy Card still has white/10 border, shadow-lg/backdrop-blur-md and CardTitle text-white; it is **not imported by active application components** and is not covered by flat-theme tests (`ui/card.tsx:4–75`).
- `cn` combines clsx then tailwind-merge (`src/lib/utils.ts:4`). React 18 forwardRef/useContext are appropriate here; React 19-only skill recommendations do not apply.

## Theme, layout, external resources

`:root` explicitly `color-scheme:dark`; no theme toggle/light palette/provider. HSL tokens correspond to background #101112, foreground #eeefef, opaque card/popover #17191b, primary sage #c9d8ca and dark primary foreground #1c241e; secondary/muted/accent/border use 210 6.666667% 17.647059%; muted foreground 201.818182 6.358382% 66.078431%; destructive 0 70%48%, destructive foreground 0 0%98%; ring primary and radius0.5rem (`UI/src/index.css:5–31`). Global box-sizing/font smoothing; body bg/text tokens, select-none/overflow-hidden; specific paths/URIs select-all; custom6px scrollbar; legacy glass-panel/card classes are flat opaque border and glow-btn only background transition (`:33–58`).

Tailwind class dark mode, HTML/source glob scanning, centered container padding2rem/max1600px. Token-color aliases consume CSS vars; semantic radii use radius adjustments; platform branding palette remains available but badges don't actively use brand gradients. Custom accordion down/up, fade-in and pulseGlow keyframes/animations are configured; sans Inter/system stack; plugins empty (`UI/tailwind.config.js:1–98`). Source uses `animate-in`, `animate-out` and `fade-in-0` utilities, but **no tailwindcss-animate plugin/dependency exists**, and those selectors are absent in committed generated CSS; current spinner and transition utilities do exist. No reduced-motion rule was found in generated CSS or source.

Both HTML files use external Google Fonts CSS and preconnects; no app CSP or referrer-policy metadata is specified in these HTML files (server policy not studied here). Covers load supplied URLs directly. Initial HTML body still carries stale `bg-penguin-bg text-penguin-text` classes although Tailwind config contains no penguin colors; valid base CSS controls actual colors (`UI/index.html:7–13`, `WWW/index.html:7–14`). Small-screen header wraps with full-width search; sidebar max-h48; main min-height/width0 and own scroll; dialogs bounded by dvh. Automated tests assert classes rather than measuring real viewport layout, contrast or native Photino behavior.

## Testing inventory, contracts and blind spots

Source-level expanded test enumeration (counting literal it.each rows, **not an executed pass count**): 169 cases across 9 test files. No coverage provider/configuration, coverage thresholds/report artifact, browser-runner integration or Playwright/Cypress dependency is declared. Vitest jsdom real child components are tested, with synthetic fixtures and mocked fetch/hook/process boundaries. No real account/session/client process mutations are performed.

| Test file under UI/tests | Expanded cases | Main coverage |
|---|---:|---|
| api/client.test.ts | 35 | rescan URLs, JSON decoding and account mapping/launch/delete, detail/error/message errors, empty200/204; all14 API wrappers exact verb/route/body and auth; header representations/redirect forcing; no-fetch disconnected; redirect mutation no retry;401 concurrent success invalidation;403 preserve; stale tokenA200/401 can't affectB; async successful-body generation recheck (`:18–234`) |
| api/session.test.ts | 36 | lazy reads, fragment-over-storage precedence/scrub-before-notify,10 malformed fragment forms, unrelated hashes, invalid persisted values, stable/idempotent snapshots, whitespace, storage getter/get/set/remove failures, scrubbing latch, connect/invalidation/unsubscribe, unrelated storage/cookies and secret-free frozen snapshot (`:18–210`) |
| components/AccountSelectorModal.test.tsx | 6 | flat scroll surface/Escape, choice button and row each once, null conflict, Close callback, fresh render clears old data (`:30–101`) |
| components/ApiSessionGate.test.tsx | 12 | disconnected announcements/dev styling, no disconnected child effects, connect/unmount, StrictMode listener cleanup, secret-clearing password and invalid entry, production default, real App auth-only bootstrap,401/late success, main initializes before root/effects, disconnected dev main (`:12–238`) |
| components/DarkTheme.test.tsx | 12 |7 approved token values + sage button pairing,5 button flat variants,6 platform/status badge variants (`:8–41`) |
| components/DialogPresentation.test.tsx | 23 | stacked/removed/caller-controlled focus restoration, flat/bounded dialogs,tabs,input,menu,tooltip,Escape trigger;4 nested manager dismissal origins;action-specific errors;filter/logout;trimmed add/busy/success;capture errors;rename/delete;switch/view/refresh/Done;pending swap;details explicit/auto launch, busy install/no-profile guidance (`:32–322`) |
| components/GameLibrary.test.tsx | 28 | mocked hook but real library/children: rescan/empty, sorting/density persistence,search/dedupe,status/Linux/list-grid,selected standby/preflight skip,multi-owner and server conflicts,loading/cache error,80→180→all/reset;8 focus combinations;metadata-body details,grid densities,failed launch/count/no spotlight,2 body modes,alert/pending selected swap (`:19–220`) |
| components/LibraryControls.test.tsx | 14 |3 list metadata click cases;settings selected state,sidebar state,search/control names;2 modes each for separated play/details,keyboard body selection,flat persistent actions,broken art fallback (`:12–105`) |
| isolation.test.tsx | 3 | unexpected relative fetch rejects;controlled DOM/fetch/spies/globals/fake timers modified; next test restored (`:4–32`) |

Setup imports jest-dom, resets singleton generation/owned storage/URL, installs default fetch mock that throws unexpected request before any network, cleanup/restores timers/mocks/globals/session after each (`UI/tests/setup.ts:1–28`). Vitest include tests/**/*.test.{ts,tsx}, setupFiles, restoreMocks=true, unstubGlobals=true, api=false, passWithNoTests=false (`UI/vitest.config.ts:4–15`). Real-app bootstrap tests deliberately provision duplicate GET sets for StrictMode. `vi.resetModules` in gate tests intentionally obtains fresh singleton shared with freshly imported client/App.

Blind spots / limitations: no tests executed here; no measured statement/branch coverage. Hook rescan success/error-reset/race behavior lacks direct unit tests. Dedupe tests don't comprehensively assert merged paths/artwork/install/account unions or mixed-case duplicate ids. Missing accounts dependency, stale removed selection, search whitespace, platform sort ties, hidden fallback targets, reopening forms/state preservation, concurrent actions/timer cleanup, multi-launch ordering and boolean-success payload handling lack targeted tests. Generation recheck after asynchronous **error** parsing is not explicitly tested; malformed error/success shape and JSON-to-text body-consumption fallback are not covered. URI path segment encoding is not tested. No physical-browser tab-cycle, mouse-outside dismissal matrix, visual screenshot/native WebView test, real external-image load, long Unicode/very large labels or complete OS/native client integration occurs. Mapping API has client contract tests but no functioning UI mapping workflow. CSS source token tests and class assertions do not prove every compiled selector/color/animation/layout behavior. Empty response as `{}` typed Game[]/Account[] can break rendering if backend incorrectly returns empty body for a list.

## Tooling/build reference and static findings

Scripts in package.json: dev=`vite`; build=`tsc && vite build`; preview=`vite preview`; test=`vitest run`; test:watch=`vitest`; typecheck=`tsc --noEmit && tsc --project tsconfig.test.json --noEmit` (`UI/package.json:6–12`). Build typechecks only src via base tsconfig, while explicit typecheck includes tests and vitest config; vite.config.ts itself is not explicitly included by these configs. No lint/format/test-coverage/preinstall/postinstall scripts at app root. package private=true, ESM type module, version1.0.0.

Vite React plugin; outDir=`../PenguinLauncher/wwwroot`, emptyOutDir=true (build overwrites backend static assets); development `/api` proxy=`http://localhost:5100`; server port/strictPort/host are not explicitly set; **no resolve aliases**. Vitest separate React plugin, no aliases. TS target/lib ES2020 + DOM/DOM.Iterable, ESNext module, bundler resolution, strict, isolatedModules, moduleDetection force, noEmit, react-jsx, allowImportingTsExtensions, skipLibCheck, consistent casing, switch-fallthrough protection; unused locals/params checks false; include src. Test config extends base, types node/vitest/jest-dom, includes tests and vitest.config.ts; no TS paths aliases. PostCSS Tailwind/autoprefixer (`UI/vite.config.ts:4–15`, `UI/tsconfig.json:1–21`, `UI/tsconfig.test.json:1–7`, `UI/postcss.config.js:1–6`).

Prioritized static findings (not patched):
1. Account filter memo misses accounts dependency; refreshed ownership fallback can stay stale (`GameLibrary.tsx:119–123,153`).
2. Rescan does not clear recovered scan error; concurrent data/scan requests lack sequencing (`useGames.ts:44–55`).
3. Mapping callback/API exists but details has no mapping control, and details association matching is case-sensitive unlike library/card/manager (`GameDetailsModal.tsx:19,28,33–35`).
4. Toast/status/local launch timers lack cancellation/cleanup; older timer can dismiss newer feedback; single busy/launch-id states do not globally serialize operations (`GameLibrary.tsx:158–160`; `AccountsManagerModal.tsx:53,72–75`; `GameCard.tsx:28–35`).
5. Request decoding trusts arbitrary shapes and malformed error JSON fallback can lose text; business success booleans not checked for swap/delete/logout (`client.ts:29–56`; `useGames.ts:60–62`; `AccountsManagerModal.tsx:167–185`).
6. Button.asChild is advertised but ignored; unused Card primitive still has legacy blur/shadow; animation utilities missing compiled definitions (`ui/button.tsx:47–57`; `ui/card.tsx:11`; `tailwind.config.js:97`; `WWW/assets/index-npkNKYyz.css:1`).
7. Manager root closure does not reset independent nested-dialog flags; selected removed account not cleaned up; whole-selector-row keyboard parity incomplete (`AccountsManagerModal.tsx:56–59,520`; `AccountSelectorModal.tsx:48–51`).
8. Show All unbounded DOM plus repeated O(account×game) ownership filtering has scalability risk; no benchmark/virtualization proof (`GameLibrary.tsx:90–100,474`; `GameCard.tsx:38`; `AccountsManagerModal.tsx:355`).

The following appendices contain exact locked dependency versions and exhaustive per-file coverage generated from the inventory; they are structural results, not installed-package/source-audit or live vulnerability claims.

## Appendix A — generated backend static assets

| Artifact | Bytes | Lines | Findings |
|---|---:|---:|---|
| WWW/assets/index-B_76knR7.js | 348,314 | 300 | Complete JS passes node --check. React production, jsx-runtime, scheduler/react-dom and Lucide1.48.0 license headers; session/client contract at line40, UI/manager/pagination/gate at line300. Generic gate contains dev-form strings, but actual bootstrap passes false. No sourceMappingURL; marker parity is not proof of full rebuild/source parity. |
| WWW/assets/index-npkNKYyz.css | 25,961 | 1 | Minified Tailwind utilities and approved :root tokens; media/grid-lg3, legacy glass/backdrop utility definitions retained. No CSS url() resources or sourceMappingURL. animate-in/out/fade-in-0 definitions and reduced-motion query absent; active neutral UI classes exist. |
| WWW/index.html | 730 | 16 | Fully read generated shell references the exact JS/CSS files above (lines10–11); references resolve. Fonts remain external; module/CSS root paths assume root hosting. |

Generated JS/CSS combined size 374,275 bytes. Native syntax checking does not exercise UI behavior or prove C# host/static serving compatibility. All assigned frontend files combined: 770,285 bytes and 10,085 inventory lines. The generated html is full-read, while the minified assets intentionally use generated-artifact-analysis.

## Appendix B — complete package-lock structural analysis

Lock v3, requires=true, app1.0.0; root declarations match package.json. 325 JSON package records = root +324 dependency records,314 top-level and10 nested copies. Every dependency record has version/resolved/integrity/license; all resolved hosts registry.npmjs.org. Dev flag268, optional flag50, devOptional flag4, engine metadata171, bin metadata24, peer metadata57. These are lock metadata counts, not counts of installed binaries or proven runtime modules.

Edge inventory:446 regular dependency edges (including root runtime),14 root dev edges,52 optional edges,145 peer edges. Resolution by nearest parent node_modules package record finds all regular/dev/optional edges.18 peer edges have no package record, **all declared optional**: msw, canvas, tsx, yaml, less, lightningcss, sass, sass-embedded, stylus, sugarss, terser, @edge-runtime/vm, @types/debug, @vitest/browser, @vitest/ui, happy-dom, bufferutil, utf-8-validate. No semantic version-range solver or peer/install execution was run; graph presence is not proof of version compatibility.

Lifecycle-script flags only esbuild0.21.5 (`package-lock.json:2940`) and optional Darwin fsevents2.3.3 (`:3076`). The lock contains hasInstallScript but **not the actual script commands/source**, so those bodies cannot be honestly audited from assigned files. Optional esbuild native packages are platform-selected0.21.5. Rollup4.63.5 includes platform-native optional packages and optional Linux x64/glibc @napi-rs/lzma-linux-x64-gnu1.5.1, whose Node engine is ^22.20 || ^24.12 || >=25 (`:966`); this is a platform-specific engine condition, not the project's universal minimum. Vite5.4.21 engine ^18.0.0 || >=20.0.0; Vitest3.2.6 engine ^18.0.0 || ^20.0.0 || >=22.0.0. whatwg-encoding3.1.1 has the only recorded deprecation, recommending @exodus/bytes; no migration was performed.

Dependency families: React18.3.1 with scheduler0.23.2; Radix dialog/dropdown/tab/tooltip with focus/dismissal/portal/presence/scroll helpers, Floating UI1.8.0/react-dom2.1.9; cva0.7.1/clsx2.1.1/tailwind-merge3.7.0; Vite5.4.21 → esbuild0.21.5/PostCSS8.5.28/Rollup4.63.5; plugin-react4.7.0 → Babel7.29.x/react-refresh0.17.0; Tailwind3.4.19 → glob/chokidar/Sucrase/PostCSS machinery; Vitest3.2.6 → expect/spy/snapshot/utils/runner/mocker and vite-node3.2.4, chai5.3.3/tiny* helpers; jsdom26.1.0 → CSS parsing/WHATWG/DOM/XML/cookie/network utilities. Repeated nested versions include pretty-format3.2.6 (Vitest subtrees) versus top3.2.7, js-tokens9 vs4, dom-accessibility-api0.6.3 vs0.5.16, lru-cache10.4.3 vs5.1.1, and picomatch4.0.7 vs2.3.2. No application dependency source packages were downloaded, and no live audit/latest-version claims are made.

### Exact direct requested versus resolved versions

| Class | Dependency | package.json request | Locked version | package-lock line |
|---|---|---|---|---:|
| runtime | @radix-ui/react-dialog | `^1.1.23` | 1.1.23 | 1109 |
| runtime | @radix-ui/react-dropdown-menu | `^2.1.24` | 2.1.24 | 1188 |
| runtime | @radix-ui/react-tabs | `^1.1.21` | 1.1.21 | 1468 |
| runtime | @radix-ui/react-tooltip | `^1.2.16` | 1.2.16 | 1498 |
| runtime | class-variance-authority | `^0.7.1` | 0.7.1 | 2738 |
| runtime | clsx | `^2.1.1` | 2.1.1 | 2750 |
| runtime | lucide-react | `^1.48.0` | 1.48.0 | 3410 |
| runtime | react | `^18.3.1` | 18.3.1 | 3834 |
| runtime | react-dom | `^18.3.1` | 18.3.1 | 3846 |
| runtime | tailwind-merge | `^3.7.0` | 3.7.0 | 4235 |
| development | @testing-library/dom | `10.4.1` | 10.4.1 | 2077 |
| development | @testing-library/jest-dom | `6.9.1` | 6.9.1 | 2097 |
| development | @testing-library/react | `16.3.0` | 16.3.0 | 2124 |
| development | @types/node | `24.0.0` | 24.0.0 | 2229 |
| development | @types/react | `^18.3.3` | 18.3.31 | 2246 |
| development | @types/react-dom | `^18.3.0` | 18.3.7 | 2257 |
| development | @vitejs/plugin-react | `^4.3.1` | 4.7.0 | 2267 |
| development | autoprefixer | `^10.4.20` | 10.6.1 | 2522 |
| development | jsdom | `26.1.0` | 26.1.0 | 3295 |
| development | postcss | `^8.4.41` | 8.5.28 | 3625 |
| development | tailwindcss | `^3.4.10` | 3.4.19 | 4245 |
| development | typescript | `^5.5.4` | 5.9.3 | 4470 |
| development | vite | `^5.4.2` | 5.4.21 | 4572 |
| development | vitest | `3.2.6` | 3.2.6 | 4655 |

### Exhaustive resolved package inventory

All324 records are listed; dependency relationships are included as declared ranges. `dev`, `optional`, `devOptional`, `install` are independent flags. Engine/bin/license/platform/peer metadata was parsed across the complete file; the table omits hashes/download URLs/script-body claims. For exact metadata use the cited lock line.

| Locked package path | Version | Flags | Direct/optional dependencies | Lock line |
|---|---|---|---|---:|
| `node_modules/@adobe/css-tools` | 4.5.0 | dev | — | 39 |
| `node_modules/@alloc/quick-lru` | 5.3.0 | dev | — | 46 |
| `node_modules/@asamuzakjp/css-color` | 3.2.0 | dev | @csstools/css-calc@^2.1.3; @csstools/css-color-parser@^3.0.9; @csstools/css-parser-algorithms@^3.0.4; @csstools/css-tokenizer@^3.0.3; lru-cache@^10.4.3 | 59 |
| `node_modules/@asamuzakjp/css-color/node_modules/lru-cache` | 10.4.3 | dev | — | 73 |
| `node_modules/@babel/code-frame` | 7.29.7 | dev | @babel/helper-validator-identifier@^7.29.7; js-tokens@^4.0.0; picocolors@^1.1.1 | 80 |
| `node_modules/@babel/compat-data` | 7.29.7 | dev | — | 95 |
| `node_modules/@babel/core` | 7.29.7 | dev | @babel/code-frame@^7.29.7; @babel/generator@^7.29.7; @babel/helper-compilation-targets@^7.29.7; @babel/helper-module-transforms@^7.29.7; @babel/helpers@^7.29.7; @babel/parser@^7.29.7; @babel/template@^7.29.7; @babel/traverse@^7.29.7; @babel/types@^7.29.7; @jridgewell/remapping@^2.3.5; convert-source-map@^2.0.0; debug@^4.1.0; gensync@^1.0.0-beta.2; json5@^2.2.3; semver@^6.3.1 | 105 |
| `node_modules/@babel/generator` | 7.29.8 | dev | @babel/parser@^7.29.8; @babel/types@^7.29.8; @jridgewell/gen-mapping@^0.3.12; @jridgewell/trace-mapping@^0.3.28; jsesc@^3.0.2 | 136 |
| `node_modules/@babel/helper-compilation-targets` | 7.29.7 | dev | @babel/compat-data@^7.29.7; @babel/helper-validator-option@^7.29.7; browserslist@^4.24.0; lru-cache@^5.1.1; semver@^6.3.1 | 153 |
| `node_modules/@babel/helper-globals` | 7.29.7 | dev | — | 170 |
| `node_modules/@babel/helper-module-imports` | 7.29.7 | dev | @babel/traverse@^7.29.7; @babel/types@^7.29.7 | 180 |
| `node_modules/@babel/helper-module-transforms` | 7.29.7 | dev | @babel/helper-module-imports@^7.29.7; @babel/helper-validator-identifier@^7.29.7; @babel/traverse@^7.29.7 | 194 |
| `node_modules/@babel/helper-plugin-utils` | 7.29.7 | dev | — | 212 |
| `node_modules/@babel/helper-string-parser` | 7.29.7 | dev | — | 222 |
| `node_modules/@babel/helper-validator-identifier` | 7.29.7 | dev | — | 232 |
| `node_modules/@babel/helper-validator-option` | 7.29.7 | dev | — | 242 |
| `node_modules/@babel/helpers` | 7.29.7 | dev | @babel/template@^7.29.7; @babel/types@^7.29.7 | 252 |
| `node_modules/@babel/parser` | 7.29.9 | dev | @babel/types@^7.29.8 | 266 |
| `node_modules/@babel/plugin-transform-react-jsx-self` | 7.29.7 | dev | @babel/helper-plugin-utils@^7.29.7 | 282 |
| `node_modules/@babel/plugin-transform-react-jsx-source` | 7.29.7 | dev | @babel/helper-plugin-utils@^7.29.7 | 298 |
| `node_modules/@babel/runtime` | 7.29.7 | dev | — | 314 |
| `node_modules/@babel/template` | 7.29.7 | dev | @babel/code-frame@^7.29.7; @babel/parser@^7.29.7; @babel/types@^7.29.7 | 324 |
| `node_modules/@babel/traverse` | 7.29.8 | dev | @babel/code-frame@^7.29.7; @babel/generator@^7.29.8; @babel/helper-globals@^7.29.7; @babel/parser@^7.29.8; @babel/template@^7.29.7; @babel/types@^7.29.8; debug@^4.3.1 | 339 |
| `node_modules/@babel/types` | 7.29.8 | dev | @babel/helper-string-parser@^7.29.7; @babel/helper-validator-identifier@^7.29.7 | 358 |
| `node_modules/@csstools/color-helpers` | 5.1.0 | dev | — | 372 |
| `node_modules/@csstools/css-calc` | 2.1.4 | dev | — | 392 |
| `node_modules/@csstools/css-color-parser` | 3.1.0 | dev | @csstools/color-helpers@^5.1.0; @csstools/css-calc@^2.1.4 | 416 |
| `node_modules/@csstools/css-parser-algorithms` | 3.0.5 | dev | — | 444 |
| `node_modules/@csstools/css-tokenizer` | 3.0.4 | dev | — | 467 |
| `node_modules/@esbuild/aix-ppc64` | 0.21.5 | dev,optional | — | 487 |
| `node_modules/@esbuild/android-arm` | 0.21.5 | dev,optional | — | 504 |
| `node_modules/@esbuild/android-arm64` | 0.21.5 | dev,optional | — | 521 |
| `node_modules/@esbuild/android-x64` | 0.21.5 | dev,optional | — | 538 |
| `node_modules/@esbuild/darwin-arm64` | 0.21.5 | dev,optional | — | 555 |
| `node_modules/@esbuild/darwin-x64` | 0.21.5 | dev,optional | — | 572 |
| `node_modules/@esbuild/freebsd-arm64` | 0.21.5 | dev,optional | — | 589 |
| `node_modules/@esbuild/freebsd-x64` | 0.21.5 | dev,optional | — | 606 |
| `node_modules/@esbuild/linux-arm` | 0.21.5 | dev,optional | — | 623 |
| `node_modules/@esbuild/linux-arm64` | 0.21.5 | dev,optional | — | 640 |
| `node_modules/@esbuild/linux-ia32` | 0.21.5 | dev,optional | — | 657 |
| `node_modules/@esbuild/linux-loong64` | 0.21.5 | dev,optional | — | 674 |
| `node_modules/@esbuild/linux-mips64el` | 0.21.5 | dev,optional | — | 691 |
| `node_modules/@esbuild/linux-ppc64` | 0.21.5 | dev,optional | — | 708 |
| `node_modules/@esbuild/linux-riscv64` | 0.21.5 | dev,optional | — | 725 |
| `node_modules/@esbuild/linux-s390x` | 0.21.5 | dev,optional | — | 742 |
| `node_modules/@esbuild/linux-x64` | 0.21.5 | dev,optional | — | 759 |
| `node_modules/@esbuild/netbsd-x64` | 0.21.5 | dev,optional | — | 776 |
| `node_modules/@esbuild/openbsd-x64` | 0.21.5 | dev,optional | — | 793 |
| `node_modules/@esbuild/sunos-x64` | 0.21.5 | dev,optional | — | 810 |
| `node_modules/@esbuild/win32-arm64` | 0.21.5 | dev,optional | — | 827 |
| `node_modules/@esbuild/win32-ia32` | 0.21.5 | dev,optional | — | 844 |
| `node_modules/@esbuild/win32-x64` | 0.21.5 | dev,optional | — | 861 |
| `node_modules/@floating-ui/core` | 1.8.0 | production | @floating-ui/utils@^0.2.12 | 878 |
| `node_modules/@floating-ui/dom` | 1.8.0 | production | @floating-ui/core@^1.8.0; @floating-ui/utils@^0.2.12 | 887 |
| `node_modules/@floating-ui/react-dom` | 2.1.9 | production | @floating-ui/dom@^1.8.0 | 897 |
| `node_modules/@floating-ui/utils` | 0.2.12 | production | — | 910 |
| `node_modules/@jridgewell/gen-mapping` | 0.3.13 | dev | @jridgewell/sourcemap-codec@^1.5.0; @jridgewell/trace-mapping@^0.3.24 | 916 |
| `node_modules/@jridgewell/remapping` | 2.3.5 | dev | @jridgewell/gen-mapping@^0.3.5; @jridgewell/trace-mapping@^0.3.24 | 927 |
| `node_modules/@jridgewell/resolve-uri` | 3.1.2 | dev | — | 938 |
| `node_modules/@jridgewell/sourcemap-codec` | 1.6.0 | dev | — | 948 |
| `node_modules/@jridgewell/trace-mapping` | 0.3.31 | dev | @jridgewell/resolve-uri@^3.1.0; @jridgewell/sourcemap-codec@^1.4.14 | 955 |
| `node_modules/@napi-rs/lzma-linux-x64-gnu` | 1.5.1 | dev,optional | — | 966 |
| `node_modules/@nodelib/fs.scandir` | 2.1.5 | dev | @nodelib/fs.stat@2.0.5; run-parallel@^1.1.9 | 986 |
| `node_modules/@nodelib/fs.stat` | 2.0.5 | dev | — | 1000 |
| `node_modules/@nodelib/fs.walk` | 1.2.8 | dev | @nodelib/fs.scandir@2.1.5; fastq@^1.6.0 | 1010 |
| `node_modules/@radix-ui/primitive` | 1.1.7 | production | — | 1024 |
| `node_modules/@radix-ui/react-arrow` | 1.1.15 | production | @radix-ui/react-primitive@2.1.10 | 1030 |
| `node_modules/@radix-ui/react-collection` | 1.1.15 | production | @radix-ui/react-compose-refs@1.1.5; @radix-ui/react-context@1.2.2; @radix-ui/react-primitive@2.1.10; @radix-ui/react-slot@1.3.3 | 1053 |
| `node_modules/@radix-ui/react-compose-refs` | 1.1.5 | production | — | 1079 |
| `node_modules/@radix-ui/react-context` | 1.2.2 | production | — | 1094 |
| `node_modules/@radix-ui/react-dialog` | 1.1.23 | production | @radix-ui/primitive@1.1.7; @radix-ui/react-compose-refs@1.1.5; @radix-ui/react-context@1.2.2; @radix-ui/react-dismissable-layer@1.1.19; @radix-ui/react-focus-guards@1.1.6; @radix-ui/react-focus-scope@1.1.16; @radix-ui/react-id@1.1.4; @radix-ui/react-portal@1.1.17; @radix-ui/react-presence@1.1.10; @radix-ui/react-primitive@2.1.10; @radix-ui/react-slot@1.3.3; @radix-ui/react-use-controllable-state@1.2.6; @radix-ui/react-use-layout-effect@1.1.4; aria-hidden@^1.2.4; react-remove-scroll@^2.7.2 | 1109 |
| `node_modules/@radix-ui/react-direction` | 1.1.4 | production | — | 1146 |
| `node_modules/@radix-ui/react-dismissable-layer` | 1.1.19 | production | @radix-ui/primitive@1.1.7; @radix-ui/react-compose-refs@1.1.5; @radix-ui/react-primitive@2.1.10; @radix-ui/react-use-callback-ref@1.1.4; @radix-ui/react-use-effect-event@0.0.5 | 1161 |
| `node_modules/@radix-ui/react-dropdown-menu` | 2.1.24 | production | @radix-ui/primitive@1.1.7; @radix-ui/react-compose-refs@1.1.5; @radix-ui/react-context@1.2.2; @radix-ui/react-id@1.1.4; @radix-ui/react-menu@2.1.24; @radix-ui/react-primitive@2.1.10; @radix-ui/react-use-controllable-state@1.2.6 | 1188 |
| `node_modules/@radix-ui/react-focus-guards` | 1.1.6 | production | — | 1217 |
| `node_modules/@radix-ui/react-focus-scope` | 1.1.16 | production | @radix-ui/react-compose-refs@1.1.5; @radix-ui/react-primitive@2.1.10; @radix-ui/react-use-callback-ref@1.1.4 | 1232 |
| `node_modules/@radix-ui/react-id` | 1.1.4 | production | @radix-ui/react-use-layout-effect@1.1.4 | 1257 |
| `node_modules/@radix-ui/react-menu` | 2.1.24 | production | @radix-ui/primitive@1.1.7; @radix-ui/react-collection@1.1.15; @radix-ui/react-compose-refs@1.1.5; @radix-ui/react-context@1.2.2; @radix-ui/react-direction@1.1.4; @radix-ui/react-dismissable-layer@1.1.19; @radix-ui/react-focus-guards@1.1.6; @radix-ui/react-focus-scope@1.1.16; @radix-ui/react-id@1.1.4; @radix-ui/react-popper@1.3.7; @radix-ui/react-portal@1.1.17; @radix-ui/react-presence@1.1.10; @radix-ui/react-primitive@2.1.10; @radix-ui/react-roving-focus@1.1.19; @radix-ui/react-slot@1.3.3; @radix-ui/react-use-callback-ref@1.1.4; aria-hidden@^1.2.4; react-remove-scroll@^2.7.2 | 1275 |
| `node_modules/@radix-ui/react-popper` | 1.3.7 | production | @floating-ui/react-dom@^2.0.0; @radix-ui/react-arrow@1.1.15; @radix-ui/react-compose-refs@1.1.5; @radix-ui/react-context@1.2.2; @radix-ui/react-primitive@2.1.10; @radix-ui/react-use-callback-ref@1.1.4; @radix-ui/react-use-layout-effect@1.1.4; @radix-ui/react-use-rect@1.1.4; @radix-ui/react-use-size@1.1.4; @radix-ui/rect@1.1.3 | 1315 |
| `node_modules/@radix-ui/react-portal` | 1.1.17 | production | @radix-ui/react-primitive@2.1.10; @radix-ui/react-use-layout-effect@1.1.4 | 1347 |
| `node_modules/@radix-ui/react-presence` | 1.1.10 | production | @radix-ui/react-use-layout-effect@1.1.4 | 1371 |
| `node_modules/@radix-ui/react-primitive` | 2.1.10 | production | @radix-ui/react-slot@1.3.3 | 1394 |
| `node_modules/@radix-ui/react-roving-focus` | 1.1.19 | production | @radix-ui/primitive@1.1.7; @radix-ui/react-collection@1.1.15; @radix-ui/react-compose-refs@1.1.5; @radix-ui/react-context@1.2.2; @radix-ui/react-direction@1.1.4; @radix-ui/react-id@1.1.4; @radix-ui/react-primitive@2.1.10; @radix-ui/react-use-callback-ref@1.1.4; @radix-ui/react-use-controllable-state@1.2.6; @radix-ui/react-use-is-hydrated@0.1.3; @radix-ui/react-use-layout-effect@1.1.4 | 1417 |
| `node_modules/@radix-ui/react-slot` | 1.3.3 | production | @radix-ui/react-compose-refs@1.1.5 | 1450 |
| `node_modules/@radix-ui/react-tabs` | 1.1.21 | production | @radix-ui/primitive@1.1.7; @radix-ui/react-context@1.2.2; @radix-ui/react-direction@1.1.4; @radix-ui/react-id@1.1.4; @radix-ui/react-presence@1.1.10; @radix-ui/react-primitive@2.1.10; @radix-ui/react-roving-focus@1.1.19; @radix-ui/react-use-controllable-state@1.2.6 | 1468 |
| `node_modules/@radix-ui/react-tooltip` | 1.2.16 | production | @radix-ui/primitive@1.1.7; @radix-ui/react-compose-refs@1.1.5; @radix-ui/react-context@1.2.2; @radix-ui/react-dismissable-layer@1.1.19; @radix-ui/react-id@1.1.4; @radix-ui/react-popper@1.3.7; @radix-ui/react-portal@1.1.17; @radix-ui/react-presence@1.1.10; @radix-ui/react-primitive@2.1.10; @radix-ui/react-slot@1.3.3; @radix-ui/react-use-controllable-state@1.2.6; @radix-ui/react-use-layout-effect@1.1.4; @radix-ui/react-visually-hidden@1.2.11 | 1498 |
| `node_modules/@radix-ui/react-use-callback-ref` | 1.1.4 | production | — | 1533 |
| `node_modules/@radix-ui/react-use-controllable-state` | 1.2.6 | production | @radix-ui/primitive@1.1.7; @radix-ui/react-use-effect-event@0.0.5; @radix-ui/react-use-layout-effect@1.1.4 | 1548 |
| `node_modules/@radix-ui/react-use-effect-event` | 0.0.5 | production | @radix-ui/react-use-layout-effect@1.1.4 | 1568 |
| `node_modules/@radix-ui/react-use-is-hydrated` | 0.1.3 | production | — | 1586 |
| `node_modules/@radix-ui/react-use-layout-effect` | 1.1.4 | production | — | 1601 |
| `node_modules/@radix-ui/react-use-rect` | 1.1.4 | production | @radix-ui/rect@1.1.3 | 1616 |
| `node_modules/@radix-ui/react-use-size` | 1.1.4 | production | @radix-ui/react-use-layout-effect@1.1.4 | 1634 |
| `node_modules/@radix-ui/react-visually-hidden` | 1.2.11 | production | @radix-ui/react-primitive@2.1.10 | 1652 |
| `node_modules/@radix-ui/rect` | 1.1.3 | production | — | 1675 |
| `node_modules/@rolldown/pluginutils` | 1.0.0-beta.27 | dev | — | 1681 |
| `node_modules/@rollup/rollup-android-arm-eabi` | 4.63.5 | dev,optional | — | 1688 |
| `node_modules/@rollup/rollup-android-arm64` | 4.63.5 | dev,optional | — | 1702 |
| `node_modules/@rollup/rollup-darwin-arm64` | 4.63.5 | dev,optional | — | 1716 |
| `node_modules/@rollup/rollup-darwin-x64` | 4.63.5 | dev,optional | — | 1730 |
| `node_modules/@rollup/rollup-freebsd-arm64` | 4.63.5 | dev,optional | — | 1744 |
| `node_modules/@rollup/rollup-freebsd-x64` | 4.63.5 | dev,optional | — | 1758 |
| `node_modules/@rollup/rollup-linux-arm-gnueabihf` | 4.63.5 | dev,optional | — | 1772 |
| `node_modules/@rollup/rollup-linux-arm-musleabihf` | 4.63.5 | dev,optional | — | 1789 |
| `node_modules/@rollup/rollup-linux-arm64-gnu` | 4.63.5 | dev,optional | — | 1806 |
| `node_modules/@rollup/rollup-linux-arm64-musl` | 4.63.5 | dev,optional | — | 1823 |
| `node_modules/@rollup/rollup-linux-loong64-gnu` | 4.63.5 | dev,optional | — | 1840 |
| `node_modules/@rollup/rollup-linux-loong64-musl` | 4.63.5 | dev,optional | — | 1857 |
| `node_modules/@rollup/rollup-linux-ppc64-gnu` | 4.63.5 | dev,optional | — | 1874 |
| `node_modules/@rollup/rollup-linux-ppc64-musl` | 4.63.5 | dev,optional | — | 1891 |
| `node_modules/@rollup/rollup-linux-riscv64-gnu` | 4.63.5 | dev,optional | — | 1908 |
| `node_modules/@rollup/rollup-linux-riscv64-musl` | 4.63.5 | dev,optional | — | 1925 |
| `node_modules/@rollup/rollup-linux-s390x-gnu` | 4.63.5 | dev,optional | — | 1942 |
| `node_modules/@rollup/rollup-linux-x64-gnu` | 4.63.5 | dev,optional | — | 1959 |
| `node_modules/@rollup/rollup-linux-x64-musl` | 4.63.5 | dev,optional | — | 1976 |
| `node_modules/@rollup/rollup-openbsd-x64` | 4.63.5 | dev,optional | — | 1993 |
| `node_modules/@rollup/rollup-openharmony-arm64` | 4.63.5 | dev,optional | — | 2007 |
| `node_modules/@rollup/rollup-win32-arm64-msvc` | 4.63.5 | dev,optional | — | 2021 |
| `node_modules/@rollup/rollup-win32-ia32-msvc` | 4.63.5 | dev,optional | — | 2035 |
| `node_modules/@rollup/rollup-win32-x64-gnu` | 4.63.5 | dev,optional | — | 2049 |
| `node_modules/@rollup/rollup-win32-x64-msvc` | 4.63.5 | dev,optional | — | 2063 |
| `node_modules/@testing-library/dom` | 10.4.1 | dev | @babel/code-frame@^7.10.4; @babel/runtime@^7.12.5; @types/aria-query@^5.0.1; aria-query@5.3.0; dom-accessibility-api@^0.5.9; lz-string@^1.5.0; picocolors@1.1.1; pretty-format@^27.0.2 | 2077 |
| `node_modules/@testing-library/jest-dom` | 6.9.1 | dev | @adobe/css-tools@^4.4.0; aria-query@^5.0.0; css.escape@^1.5.1; dom-accessibility-api@^0.6.3; picocolors@^1.1.1; redent@^3.0.0 | 2097 |
| `node_modules/@testing-library/jest-dom/node_modules/dom-accessibility-api` | 0.6.3 | dev | — | 2117 |
| `node_modules/@testing-library/react` | 16.3.0 | dev | @babel/runtime@^7.12.5 | 2124 |
| `node_modules/@types/aria-query` | 5.0.4 | dev | — | 2152 |
| `node_modules/@types/babel__core` | 7.20.5 | dev | @babel/parser@^7.20.7; @babel/types@^7.20.7; @types/babel__generator@*; @types/babel__template@*; @types/babel__traverse@* | 2159 |
| `node_modules/@types/babel__generator` | 7.27.0 | dev | @babel/types@^7.0.0 | 2173 |
| `node_modules/@types/babel__template` | 7.4.4 | dev | @babel/parser@^7.1.0; @babel/types@^7.0.0 | 2183 |
| `node_modules/@types/babel__traverse` | 7.28.0 | dev | @babel/types@^7.28.2 | 2194 |
| `node_modules/@types/chai` | 5.2.3 | dev | @types/deep-eql@*; assertion-error@^2.0.1 | 2204 |
| `node_modules/@types/deep-eql` | 4.0.2 | dev | — | 2215 |
| `node_modules/@types/estree` | 1.0.9 | dev | — | 2222 |
| `node_modules/@types/node` | 24.0.0 | dev | undici-types@~7.8.0 | 2229 |
| `node_modules/@types/prop-types` | 15.7.15 | devOptional | — | 2239 |
| `node_modules/@types/react` | 18.3.31 | devOptional | @types/prop-types@*; csstype@^3.2.2 | 2246 |
| `node_modules/@types/react-dom` | 18.3.7 | devOptional | — | 2257 |
| `node_modules/@vitejs/plugin-react` | 4.7.0 | dev | @babel/core@^7.28.0; @babel/plugin-transform-react-jsx-self@^7.27.1; @babel/plugin-transform-react-jsx-source@^7.27.1; @rolldown/pluginutils@1.0.0-beta.27; @types/babel__core@^7.20.5; react-refresh@^0.17.0 | 2267 |
| `node_modules/@vitest/expect` | 3.2.6 | dev | @types/chai@^5.2.2; @vitest/spy@3.2.6; @vitest/utils@3.2.6; chai@^5.2.0; tinyrainbow@^2.0.0 | 2288 |
| `node_modules/@vitest/mocker` | 3.2.6 | dev | @vitest/spy@3.2.6; estree-walker@^3.0.3; magic-string@^0.30.17 | 2305 |
| `node_modules/@vitest/pretty-format` | 3.2.7 | dev | tinyrainbow@^2.0.0 | 2332 |
| `node_modules/@vitest/runner` | 3.2.6 | dev | @vitest/utils@3.2.6; pathe@^2.0.3; strip-literal@^3.0.0 | 2345 |
| `node_modules/@vitest/snapshot` | 3.2.6 | dev | @vitest/pretty-format@3.2.6; magic-string@^0.30.17; pathe@^2.0.3 | 2360 |
| `node_modules/@vitest/snapshot/node_modules/@vitest/pretty-format` | 3.2.6 | dev | tinyrainbow@^2.0.0 | 2375 |
| `node_modules/@vitest/spy` | 3.2.6 | dev | tinyspy@^4.0.3 | 2388 |
| `node_modules/@vitest/utils` | 3.2.6 | dev | @vitest/pretty-format@3.2.6; loupe@^3.1.4; tinyrainbow@^2.0.0 | 2401 |
| `node_modules/@vitest/utils/node_modules/@vitest/pretty-format` | 3.2.6 | dev | tinyrainbow@^2.0.0 | 2416 |
| `node_modules/agent-base` | 7.1.4 | dev | — | 2429 |
| `node_modules/ansi-regex` | 5.0.1 | dev | — | 2439 |
| `node_modules/ansi-styles` | 5.2.0 | dev | — | 2449 |
| `node_modules/any-promise` | 1.3.0 | dev | — | 2462 |
| `node_modules/anymatch` | 3.1.3 | dev | normalize-path@^3.0.0; picomatch@^2.0.4 | 2469 |
| `node_modules/arg` | 5.0.2 | dev | — | 2483 |
| `node_modules/aria-hidden` | 1.2.6 | production | tslib@^2.0.0 | 2490 |
| `node_modules/aria-query` | 5.3.0 | dev | dequal@^2.0.3 | 2502 |
| `node_modules/assertion-error` | 2.0.1 | dev | — | 2512 |
| `node_modules/autoprefixer` | 10.6.1 | dev | browserslist@^4.28.9; caniuse-lite@^1.0.30001810; fraction.js@^5.3.4; picocolors@^1.1.1; postcss-value-parser@^4.2.0 | 2522 |
| `node_modules/baseline-browser-mapping` | 2.11.26 | dev | — | 2559 |
| `node_modules/binary-extensions` | 2.3.0 | dev | — | 2572 |
| `node_modules/braces` | 3.0.3 | dev | fill-range@^7.1.1 | 2585 |
| `node_modules/browserslist` | 4.29.3 | dev | baseline-browser-mapping@^2.11.26; caniuse-lite@^1.0.30001813; electron-to-chromium@^1.5.439; node-releases@^2.0.57; update-browserslist-db@^1.3.3 | 2598 |
| `node_modules/cac` | 6.7.14 | dev | — | 2632 |
| `node_modules/camelcase-css` | 2.0.1 | dev | — | 2642 |
| `node_modules/caniuse-lite` | 1.0.30001813 | dev | — | 2652 |
| `node_modules/chai` | 5.3.3 | dev | assertion-error@^2.0.1; check-error@^2.1.1; deep-eql@^5.0.1; loupe@^3.1.0; pathval@^2.0.0 | 2673 |
| `node_modules/check-error` | 2.1.3 | dev | — | 2690 |
| `node_modules/chokidar` | 3.6.0 | dev | anymatch@~3.1.2; braces@~3.0.2; glob-parent@~5.1.2; is-binary-path@~2.1.0; is-glob@~4.0.1; normalize-path@~3.0.0; readdirp@~3.6.0; optional: fsevents@~2.3.2 | 2700 |
| `node_modules/chokidar/node_modules/glob-parent` | 5.1.2 | dev | is-glob@^4.0.1 | 2725 |
| `node_modules/class-variance-authority` | 0.7.1 | production | clsx@^2.1.1 | 2738 |
| `node_modules/clsx` | 2.1.1 | production | — | 2750 |
| `node_modules/commander` | 4.1.1 | dev | — | 2759 |
| `node_modules/convert-source-map` | 2.0.0 | dev | — | 2769 |
| `node_modules/css.escape` | 1.5.1 | dev | — | 2776 |
| `node_modules/cssesc` | 3.0.0 | dev | — | 2783 |
| `node_modules/cssstyle` | 4.6.0 | dev | @asamuzakjp/css-color@^3.2.0; rrweb-cssom@^0.8.0 | 2796 |
| `node_modules/csstype` | 3.2.3 | devOptional | — | 2810 |
| `node_modules/data-urls` | 5.0.0 | dev | whatwg-mimetype@^4.0.0; whatwg-url@^14.0.0 | 2817 |
| `node_modules/debug` | 4.4.3 | dev | ms@^2.1.3 | 2831 |
| `node_modules/decimal.js` | 10.6.0 | dev | — | 2849 |
| `node_modules/deep-eql` | 5.0.2 | dev | — | 2856 |
| `node_modules/dequal` | 2.0.3 | dev | — | 2866 |
| `node_modules/detect-node-es` | 1.1.0 | production | — | 2876 |
| `node_modules/didyoumean` | 1.2.2 | dev | — | 2882 |
| `node_modules/dlv` | 1.1.3 | dev | — | 2889 |
| `node_modules/dom-accessibility-api` | 0.5.16 | dev | — | 2896 |
| `node_modules/electron-to-chromium` | 1.5.440 | dev | — | 2903 |
| `node_modules/entities` | 6.0.1 | dev | — | 2910 |
| `node_modules/es-errors` | 1.3.0 | dev | — | 2923 |
| `node_modules/es-module-lexer` | 1.7.0 | dev | — | 2933 |
| `node_modules/esbuild` | 0.21.5 | dev, install | —; optional: @esbuild/aix-ppc64@0.21.5; @esbuild/android-arm@0.21.5; @esbuild/android-arm64@0.21.5; @esbuild/android-x64@0.21.5; @esbuild/darwin-arm64@0.21.5; @esbuild/darwin-x64@0.21.5; @esbuild/freebsd-arm64@0.21.5; @esbuild/freebsd-x64@0.21.5; @esbuild/linux-arm@0.21.5; @esbuild/linux-arm64@0.21.5; @esbuild/linux-ia32@0.21.5; @esbuild/linux-loong64@0.21.5; @esbuild/linux-mips64el@0.21.5; @esbuild/linux-ppc64@0.21.5; @esbuild/linux-riscv64@0.21.5; @esbuild/linux-s390x@0.21.5; @esbuild/linux-x64@0.21.5; @esbuild/netbsd-x64@0.21.5; @esbuild/openbsd-x64@0.21.5; @esbuild/sunos-x64@0.21.5; @esbuild/win32-arm64@0.21.5; @esbuild/win32-ia32@0.21.5; @esbuild/win32-x64@0.21.5 | 2940 |
| `node_modules/escalade` | 3.2.0 | dev | — | 2979 |
| `node_modules/estree-walker` | 3.0.3 | dev | @types/estree@^1.0.0 | 2989 |
| `node_modules/expect-type` | 1.4.0 | dev | — | 2999 |
| `node_modules/fast-glob` | 3.3.3 | dev | @nodelib/fs.stat@^2.0.2; @nodelib/fs.walk@^1.2.3; glob-parent@^5.1.2; merge2@^1.3.0; micromatch@^4.0.8 | 3009 |
| `node_modules/fast-glob/node_modules/glob-parent` | 5.1.2 | dev | is-glob@^4.0.1 | 3026 |
| `node_modules/fastq` | 1.20.3 | dev | reusify@^1.0.4 | 3039 |
| `node_modules/fill-range` | 7.1.1 | dev | to-regex-range@^5.0.1 | 3049 |
| `node_modules/fraction.js` | 5.3.4 | dev | — | 3062 |
| `node_modules/fsevents` | 2.3.3 | dev,optional, install | — | 3076 |
| `node_modules/function-bind` | 1.1.2 | dev | — | 3091 |
| `node_modules/gensync` | 1.0.0-beta.2 | dev | — | 3101 |
| `node_modules/get-nonce` | 1.0.1 | production | — | 3111 |
| `node_modules/glob-parent` | 6.0.2 | dev | is-glob@^4.0.3 | 3120 |
| `node_modules/hasown` | 2.0.4 | dev | function-bind@^1.1.2 | 3133 |
| `node_modules/html-encoding-sniffer` | 4.0.0 | dev | whatwg-encoding@^3.1.1 | 3146 |
| `node_modules/http-proxy-agent` | 7.0.2 | dev | agent-base@^7.1.0; debug@^4.3.4 | 3159 |
| `node_modules/https-proxy-agent` | 7.0.6 | dev | agent-base@^7.1.2; debug@4 | 3173 |
| `node_modules/iconv-lite` | 0.6.3 | dev | safer-buffer@>= 2.1.2 < 3.0.0 | 3187 |
| `node_modules/indent-string` | 4.0.0 | dev | — | 3200 |
| `node_modules/is-binary-path` | 2.1.0 | dev | binary-extensions@^2.0.0 | 3210 |
| `node_modules/is-core-module` | 2.17.0 | dev | hasown@^2.0.4 | 3223 |
| `node_modules/is-extglob` | 2.1.1 | dev | — | 3239 |
| `node_modules/is-glob` | 4.0.3 | dev | is-extglob@^2.1.1 | 3249 |
| `node_modules/is-number` | 7.0.0 | dev | — | 3262 |
| `node_modules/is-potential-custom-element-name` | 1.0.1 | dev | — | 3272 |
| `node_modules/jiti` | 1.21.7 | dev | — | 3279 |
| `node_modules/js-tokens` | 4.0.0 | production | — | 3289 |
| `node_modules/jsdom` | 26.1.0 | dev | cssstyle@^4.2.1; data-urls@^5.0.0; decimal.js@^10.5.0; html-encoding-sniffer@^4.0.0; http-proxy-agent@^7.0.2; https-proxy-agent@^7.0.6; is-potential-custom-element-name@^1.0.1; nwsapi@^2.2.16; parse5@^7.2.1; rrweb-cssom@^0.8.0; saxes@^6.0.0; symbol-tree@^3.2.4; tough-cookie@^5.1.1; w3c-xmlserializer@^5.0.0; webidl-conversions@^7.0.0; whatwg-encoding@^3.1.1; whatwg-mimetype@^4.0.0; whatwg-url@^14.1.1; ws@^8.18.0; xml-name-validator@^5.0.0 | 3295 |
| `node_modules/jsesc` | 3.1.0 | dev | — | 3335 |
| `node_modules/json5` | 2.2.3 | dev | — | 3348 |
| `node_modules/lilconfig` | 3.1.3 | dev | — | 3361 |
| `node_modules/lines-and-columns` | 1.2.4 | dev | — | 3374 |
| `node_modules/loose-envify` | 1.4.0 | production | js-tokens@^3.0.0 &#124;&#124; ^4.0.0 | 3381 |
| `node_modules/loupe` | 3.2.1 | dev | — | 3393 |
| `node_modules/lru-cache` | 5.1.1 | dev | yallist@^3.0.2 | 3400 |
| `node_modules/lucide-react` | 1.48.0 | production | — | 3410 |
| `node_modules/lz-string` | 1.5.0 | dev | — | 3419 |
| `node_modules/magic-string` | 0.30.21 | dev | @jridgewell/sourcemap-codec@^1.5.5 | 3429 |
| `node_modules/merge2` | 1.4.1 | dev | — | 3439 |
| `node_modules/micromatch` | 4.0.8 | dev | braces@^3.0.3; picomatch@^2.3.1 | 3449 |
| `node_modules/min-indent` | 1.0.1 | dev | — | 3463 |
| `node_modules/ms` | 2.1.3 | dev | — | 3473 |
| `node_modules/mz` | 2.7.0 | dev | any-promise@^1.0.0; object-assign@^4.0.1; thenify-all@^1.0.0 | 3480 |
| `node_modules/nanoid` | 3.3.19 | dev | — | 3492 |
| `node_modules/node-releases` | 2.0.57 | dev | — | 3511 |
| `node_modules/normalize-path` | 3.0.0 | dev | — | 3521 |
| `node_modules/nwsapi` | 2.2.28 | dev | — | 3531 |
| `node_modules/object-assign` | 4.1.1 | dev | — | 3538 |
| `node_modules/object-hash` | 3.0.0 | dev | — | 3548 |
| `node_modules/parse5` | 7.3.0 | dev | entities@^6.0.0 | 3558 |
| `node_modules/path-parse` | 1.0.7 | dev | — | 3571 |
| `node_modules/pathe` | 2.0.3 | dev | — | 3578 |
| `node_modules/pathval` | 2.0.1 | dev | — | 3585 |
| `node_modules/picocolors` | 1.1.1 | dev | — | 3595 |
| `node_modules/picomatch` | 2.3.2 | dev | — | 3602 |
| `node_modules/pirates` | 4.0.7 | dev | — | 3615 |
| `node_modules/postcss` | 8.5.28 | dev | nanoid@^3.3.18; picocolors@^1.1.1; source-map-js@^1.2.1 | 3625 |
| `node_modules/postcss-import` | 15.1.0 | dev | postcss-value-parser@^4.0.0; read-cache@^1.0.0; resolve@^1.1.7 | 3654 |
| `node_modules/postcss-js` | 4.1.0 | dev | camelcase-css@^2.0.1 | 3672 |
| `node_modules/postcss-load-config` | 6.0.1 | dev | lilconfig@^3.1.1 | 3698 |
| `node_modules/postcss-nested` | 6.2.0 | dev | postcss-selector-parser@^6.1.1 | 3741 |
| `node_modules/postcss-selector-parser` | 6.1.4 | dev | cssesc@^3.0.0; util-deprecate@^1.0.2 | 3767 |
| `node_modules/postcss-value-parser` | 4.2.0 | dev | — | 3781 |
| `node_modules/pretty-format` | 27.5.1 | dev | ansi-regex@^5.0.1; ansi-styles@^5.0.0; react-is@^17.0.1 | 3788 |
| `node_modules/punycode` | 2.3.1 | dev | — | 3803 |
| `node_modules/queue-microtask` | 1.2.3 | dev | — | 3813 |
| `node_modules/react` | 18.3.1 | production | loose-envify@^1.1.0 | 3834 |
| `node_modules/react-dom` | 18.3.1 | production | loose-envify@^1.1.0; scheduler@^0.23.2 | 3846 |
| `node_modules/react-is` | 17.0.2 | dev | — | 3859 |
| `node_modules/react-refresh` | 0.17.0 | dev | — | 3866 |
| `node_modules/react-remove-scroll` | 2.7.2 | production | react-remove-scroll-bar@^2.3.7; react-style-singleton@^2.2.3; tslib@^2.1.0; use-callback-ref@^1.3.3; use-sidecar@^1.1.3 | 3876 |
| `node_modules/react-remove-scroll-bar` | 2.3.8 | production | react-style-singleton@^2.2.2; tslib@^2.0.0 | 3901 |
| `node_modules/react-style-singleton` | 2.2.3 | production | get-nonce@^1.0.0; tslib@^2.0.0 | 3923 |
| `node_modules/read-cache` | 1.0.2 | dev | — | 3945 |
| `node_modules/readdirp` | 3.6.0 | dev | picomatch@^2.2.1 | 3952 |
| `node_modules/redent` | 3.0.0 | dev | indent-string@^4.0.0; strip-indent@^3.0.0 | 3965 |
| `node_modules/resolve` | 1.22.12 | dev | es-errors@^1.3.0; is-core-module@^2.16.1; path-parse@^1.0.7; supports-preserve-symlinks-flag@^1.0.0 | 3979 |
| `node_modules/reusify` | 1.1.0 | dev | — | 4001 |
| `node_modules/rollup` | 4.63.5 | dev | @types/estree@1.0.9; optional: @napi-rs/lzma-linux-x64-gnu@1.5.1; @rollup/rollup-android-arm-eabi@4.63.5; @rollup/rollup-android-arm64@4.63.5; @rollup/rollup-darwin-arm64@4.63.5; @rollup/rollup-darwin-x64@4.63.5; @rollup/rollup-freebsd-arm64@4.63.5; @rollup/rollup-freebsd-x64@4.63.5; @rollup/rollup-linux-arm-gnueabihf@4.63.5; @rollup/rollup-linux-arm-musleabihf@4.63.5; @rollup/rollup-linux-arm64-gnu@4.63.5; @rollup/rollup-linux-arm64-musl@4.63.5; @rollup/rollup-linux-loong64-gnu@4.63.5; @rollup/rollup-linux-loong64-musl@4.63.5; @rollup/rollup-linux-ppc64-gnu@4.63.5; @rollup/rollup-linux-ppc64-musl@4.63.5; @rollup/rollup-linux-riscv64-gnu@4.63.5; @rollup/rollup-linux-riscv64-musl@4.63.5; @rollup/rollup-linux-s390x-gnu@4.63.5; @rollup/rollup-linux-x64-gnu@4.63.5; @rollup/rollup-linux-x64-musl@4.63.5; @rollup/rollup-openbsd-x64@4.63.5; @rollup/rollup-openharmony-arm64@4.63.5; @rollup/rollup-win32-arm64-msvc@4.63.5; @rollup/rollup-win32-ia32-msvc@4.63.5; @rollup/rollup-win32-x64-gnu@4.63.5; @rollup/rollup-win32-x64-msvc@4.63.5; fsevents@~2.3.2 | 4012 |
| `node_modules/rrweb-cssom` | 0.8.0 | dev | — | 4058 |
| `node_modules/run-parallel` | 1.2.0 | dev | queue-microtask@^1.2.2 | 4065 |
| `node_modules/safer-buffer` | 2.1.2 | dev | — | 4089 |
| `node_modules/saxes` | 6.0.0 | dev | xmlchars@^2.2.0 | 4096 |
| `node_modules/scheduler` | 0.23.2 | production | loose-envify@^1.1.0 | 4109 |
| `node_modules/semver` | 6.3.1 | dev | — | 4118 |
| `node_modules/siginfo` | 2.0.0 | dev | — | 4128 |
| `node_modules/source-map-js` | 1.2.1 | dev | — | 4135 |
| `node_modules/stackback` | 0.0.2 | dev | — | 4145 |
| `node_modules/std-env` | 3.10.0 | dev | — | 4152 |
| `node_modules/strip-indent` | 3.0.0 | dev | min-indent@^1.0.0 | 4159 |
| `node_modules/strip-literal` | 3.1.0 | dev | js-tokens@^9.0.1 | 4172 |
| `node_modules/strip-literal/node_modules/js-tokens` | 9.0.1 | dev | — | 4185 |
| `node_modules/sucrase` | 3.35.1 | dev | @jridgewell/gen-mapping@^0.3.2; commander@^4.0.0; lines-and-columns@^1.1.6; mz@^2.7.0; pirates@^4.0.1; tinyglobby@^0.2.11; ts-interface-checker@^0.1.9 | 4192 |
| `node_modules/supports-preserve-symlinks-flag` | 1.0.0 | dev | — | 4215 |
| `node_modules/symbol-tree` | 3.2.4 | dev | — | 4228 |
| `node_modules/tailwind-merge` | 3.7.0 | production | — | 4235 |
| `node_modules/tailwindcss` | 3.4.19 | dev | @alloc/quick-lru@^5.2.0; arg@^5.0.2; chokidar@^3.6.0; didyoumean@^1.2.2; dlv@^1.1.3; fast-glob@^3.3.2; glob-parent@^6.0.2; is-glob@^4.0.3; jiti@^1.21.7; lilconfig@^3.1.3; micromatch@^4.0.8; normalize-path@^3.0.0; object-hash@^3.0.0; picocolors@^1.1.1; postcss@^8.4.47; postcss-import@^15.1.0; postcss-js@^4.0.1; postcss-load-config@^4.0.2 &#124;&#124; ^5.0 &#124;&#124; ^6.0; postcss-nested@^6.2.0; postcss-selector-parser@^6.1.2; resolve@^1.22.8; sucrase@^3.35.0 | 4245 |
| `node_modules/thenify` | 3.3.1 | dev | any-promise@^1.0.0 | 4283 |
| `node_modules/thenify-all` | 1.6.0 | dev | thenify@>= 3.1.0 < 4 | 4293 |
| `node_modules/tinybench` | 2.9.0 | dev | — | 4306 |
| `node_modules/tinyexec` | 0.3.2 | dev | — | 4313 |
| `node_modules/tinyglobby` | 0.2.17 | dev | fdir@^6.5.0; picomatch@^4.0.4 | 4320 |
| `node_modules/tinyglobby/node_modules/fdir` | 6.5.0 | dev | — | 4337 |
| `node_modules/tinyglobby/node_modules/picomatch` | 4.0.7 | dev | — | 4355 |
| `node_modules/tinypool` | 1.1.1 | dev | — | 4368 |
| `node_modules/tinyrainbow` | 2.0.0 | dev | — | 4378 |
| `node_modules/tinyspy` | 4.0.6 | dev | — | 4388 |
| `node_modules/tldts` | 6.1.86 | dev | tldts-core@^6.1.86 | 4398 |
| `node_modules/tldts-core` | 6.1.86 | dev | — | 4411 |
| `node_modules/to-regex-range` | 5.0.1 | dev | is-number@^7.0.0 | 4418 |
| `node_modules/tough-cookie` | 5.1.2 | dev | tldts@^6.1.32 | 4431 |
| `node_modules/tr46` | 5.1.1 | dev | punycode@^2.3.1 | 4444 |
| `node_modules/ts-interface-checker` | 0.1.13 | dev | — | 4457 |
| `node_modules/tslib` | 2.8.1 | production | — | 4464 |
| `node_modules/typescript` | 5.9.3 | dev | — | 4470 |
| `node_modules/undici-types` | 7.8.0 | dev | — | 4484 |
| `node_modules/update-browserslist-db` | 1.3.3 | dev | escalade@^3.2.0; picocolors@^1.1.1 | 4491 |
| `node_modules/use-callback-ref` | 1.3.3 | production | tslib@^2.0.0 | 4522 |
| `node_modules/use-sidecar` | 1.1.3 | production | detect-node-es@^1.1.0; tslib@^2.0.0 | 4543 |
| `node_modules/util-deprecate` | 1.0.2 | dev | — | 4565 |
| `node_modules/vite` | 5.4.21 | dev | esbuild@^0.21.3; postcss@^8.4.43; rollup@^4.20.0; optional: fsevents@~2.3.3 | 4572 |
| `node_modules/vite-node` | 3.2.4 | dev | cac@^6.7.14; debug@^4.4.1; es-module-lexer@^1.7.0; pathe@^2.0.3; vite@^5.0.0 &#124;&#124; ^6.0.0 &#124;&#124; ^7.0.0-0 | 4632 |
| `node_modules/vitest` | 3.2.6 | dev | @types/chai@^5.2.2; @vitest/expect@3.2.6; @vitest/mocker@3.2.6; @vitest/pretty-format@^3.2.6; @vitest/runner@3.2.6; @vitest/snapshot@3.2.6; @vitest/spy@3.2.6; @vitest/utils@3.2.6; chai@^5.2.0; debug@^4.4.1; expect-type@^1.2.1; magic-string@^0.30.17; pathe@^2.0.3; picomatch@^4.0.2; std-env@^3.9.0; tinybench@^2.9.0; tinyexec@^0.3.2; tinyglobby@^0.2.14; tinypool@^1.1.1; tinyrainbow@^2.0.0; vite@^5.0.0 &#124;&#124; ^6.0.0 &#124;&#124; ^7.0.0-0; vite-node@3.2.4; why-is-node-running@^2.3.0 | 4655 |
| `node_modules/vitest/node_modules/picomatch` | 4.0.7 | dev | — | 4728 |
| `node_modules/w3c-xmlserializer` | 5.0.0 | dev | xml-name-validator@^5.0.0 | 4741 |
| `node_modules/webidl-conversions` | 7.0.0 | dev | — | 4754 |
| `node_modules/whatwg-encoding` | 3.1.1 | dev | iconv-lite@0.6.3 | 4764 |
| `node_modules/whatwg-mimetype` | 4.0.0 | dev | — | 4778 |
| `node_modules/whatwg-url` | 14.2.0 | dev | tr46@^5.1.0; webidl-conversions@^7.0.0 | 4788 |
| `node_modules/why-is-node-running` | 2.3.0 | dev | siginfo@^2.0.0; stackback@0.0.2 | 4802 |
| `node_modules/ws` | 8.22.0 | dev | — | 4819 |
| `node_modules/xml-name-validator` | 5.0.0 | dev | — | 4841 |
| `node_modules/xmlchars` | 2.2.0 | dev | — | 4851 |
| `node_modules/yallist` | 3.1.1 | dev | — | 4858 |

## Appendix C — exhaustive per-file coverage ledger

Machine-readable authority: frontend.coverage.json (exact48-entry array). Full-read45, structured-analysis1, generated-artifact-analysis2. Every entry has path, inspection, semantic summary, path:line evidence and limitations.

| Path | Inspection | Summary |
|---|---|---|
| `src/PenguinLauncher/wwwroot/assets/index-B_76knR7.js` | generated-artifact-analysis | Full-file hash and successful native Node syntax validation; React/scheduler/react-dom/Lucide licenses, session/client markers and generation/redirect contract excerpts, application markers and production bootstrap allowDevelopmentEntry=false inspected. |
| `src/PenguinLauncher/wwwroot/assets/index-npkNKYyz.css` | generated-artifact-analysis | Full-file hash, generated CSS theme token/selector/media/query/URL analysis; matches approved palette, responsive lg grid selectors and retained glass/blur utility; animate-in/out/fade-in-0 and reduced-motion selectors absent. |
| `src/PenguinLauncher/wwwroot/index.html` | full-read | Generated HTML shell fully read: external Inter font/preconnects and root, exact cross-origin module/CSS hashed asset references resolve to assigned artifacts; stale penguin body classes remain. |
| `src/penguinlauncher-ui/index.html` | full-read | HTML entry/root, external Inter font/preconnects, module /src/main.tsx, stale penguin body color classes. |
| `src/penguinlauncher-ui/package-lock.json` | structured-analysis | Parsed complete lockfile v3: 325 entries including root, 324 resolved package entries; inspected versions, required/optional/peer dependency edges, platform/engine/license/bin/integrity/deprecation/install-script metadata and root synchronization. Exhaustive package table in frontend.md. |
| `src/penguinlauncher-ui/package.json` | full-read | Private ESM app; 6 exact dev/build/preview/test/watch/typecheck scripts; 10 runtime and 14 dev dependency declarations; no install lifecycle scripts. |
| `src/penguinlauncher-ui/postcss.config.js` | full-read | PostCSS composes Tailwind CSS and autoprefixer, with no additional plugins. |
| `src/penguinlauncher-ui/src/App.tsx` | full-read | Stateless root delegates all connected application UI to GameLibrary. |
| `src/penguinlauncher-ui/src/api/client.ts` | full-read | 14 typed relative HTTP wrappers and request transport: forced bearer auth/redirect error, no disconnected fetch/retry, generation gates, 401 invalidation, error-priority and empty/raw-text decoding. |
| `src/penguinlauncher-ui/src/api/session.ts` | full-read | Closure session state machine: strict canonical token, generation snapshots/subscriptions, owned sessionStorage, fragment precedence and full hash scrub, idempotence, stale invalidation and permanent scrub-failure latch. |
| `src/penguinlauncher-ui/src/components/AccountSelectorModal.tsx` | full-read | Controlled conflict dialog with title/description, current-profile badge, click row and propagation-safe native launch choice, Close/Escape cancellation; mouse row itself has no keyboard role. |
| `src/penguinlauncher-ui/src/components/AccountsManagerModal.tsx` | full-read | Controlled manager plus independent sibling add/capture/rename/delete dialogs; tabs/counts/previews, account switch/logout/navigation/refresh, trimmed form validation, labeled fieldsets, action-scoped errors and single busy/status timeout. |
| `src/penguinlauncher-ui/src/components/ApiSessionGate.tsx` | full-read | Injected external-store gate suppresses/unmounts children when disconnected; production relaunch guidance and optional development password-ref form that clears entered token before connect. |
| `src/penguinlauncher-ui/src/components/GameCard.tsx` | full-read | Grid article with density artwork aspect ratio, lazy/error art fallback, ownership/mismatch badges; keyboard details body and separate Play/Install and Details buttons; local launching plus uncleaned delayed reset. |
| `src/penguinlauncher-ui/src/components/GameDetailsModal.tsx` | full-read | Metadata/account-launch dialog; exact-case owner association, nullable artwork/path/URI, install/launch labels, disabled pending actions; onMapAccount accepted but unused. |
| `src/penguinlauncher-ui/src/components/GameLibrary.tsx` | full-read | Main orchestrator: exact-id dedupe/merged metadata, case-insensitive owner filtering, global counts, 80/+100/all client pagination, view/density/sort, preflight and chosen-account launch state, manager/details/conflict, hook error and timed toasts; accounts missing from filter memo dependencies. |
| `src/penguinlauncher-ui/src/components/GameListItem.tsx` | full-read | List article with selected border, lazy/error artwork, metadata ownership/install states, keyboard details-select body and separate actions; local pending/delayed reset. |
| `src/penguinlauncher-ui/src/components/Sidebar.tsx` | full-read | Fully controlled installation/platform/account filters with overall counts and pressed state; platform choice clears account, account choice preserves platform; responsive bounded nav and LinuxNative. |
| `src/penguinlauncher-ui/src/components/TopBar.tsx` | full-read | Fully controlled search/clear, pressed grid/list, Radix menu sort/density radio roles, system/game/account count indicators, Accounts action and loading-disabled rescan. |
| `src/penguinlauncher-ui/src/components/ui/badge.tsx` | full-read | cva div badge variants including identical neutral platform variants, emerald active, secondary/destructive/outline/default; cn merges caller classes. |
| `src/penguinlauncher-ui/src/components/ui/button.tsx` | full-read | Forwarded native button with cva variants/sizes, disabled/focus styling; asChild declared and consumed but ignored, glow equivalent to default. |
| `src/penguinlauncher-ui/src/components/ui/card.tsx` | full-read | Forwarded Card/Header/Title/Description/Content/Footer wrappers; legacy blur/shadow and white title remain; unused by active application components. |
| `src/penguinlauncher-ui/src/components/ui/dialog.tsx` | full-read | Radix root controlled/uncontrolled wrapper plus captured-origin focus context; caller-aware modal restore/fallback/newer-dialog preservation; portal, opaque overlay/content scrolling, title/description and named close control. |
| `src/penguinlauncher-ui/src/components/ui/dropdown-menu.tsx` | full-read | Radix aliases and forwarded neutral portal/submenu/content/items/separator wrappers; inset, selected/focused/disabled support; bounded available-height overflow, default sideOffset 4. |
| `src/penguinlauncher-ui/src/components/ui/input.tsx` | full-read | Forwarded native input prop passthrough, neutral border/background, placeholder/file/focus/disabled styling; consumer supplies labels. |
| `src/penguinlauncher-ui/src/components/ui/tabs.tsx` | full-read | Radix root/list/trigger/content wrappers with neutral surfaces, active/focus/disabled styles; account manager uses plain pressed buttons instead. |
| `src/penguinlauncher-ui/src/components/ui/tooltip.tsx` | full-read | Radix provider/root/trigger aliases and forwarded content with bounded width, wrap, neutral colors and sideOffset 4; no local Portal wrapper. |
| `src/penguinlauncher-ui/src/hooks/useGames.ts` | full-read | Data/pending/error hook: independent mount requests, optional account/system failures, games cache on errors, scan then account refresh, swap then refresh; no clear-old-error on rescan, dedupe/cancellation or sequencing. |
| `src/penguinlauncher-ui/src/index.css` | full-read | Approved opaque dark HSL tokens/color-scheme, global smoothing/body overflow, scrollbars, flat legacy glass and glow transition; no light or reduced-motion theme. |
| `src/penguinlauncher-ui/src/lib/utils.ts` | full-read | cn utility joins conditional classes with clsx then resolves Tailwind conflicts using twMerge. |
| `src/penguinlauncher-ui/src/main.tsx` | full-read | Initializes and scrubs singleton session before createRoot; StrictMode and development-flag session gate wrap App. |
| `src/penguinlauncher-ui/src/types/index.ts` | full-read | Platform/game/account/launch/conflict/preflight/system DTOs and all install/view/density/sort literal unions; client-only static contracts. |
| `src/penguinlauncher-ui/src/vite-env.d.ts` | full-read | Vite client ambient typing reference used for import.meta.env. |
| `src/penguinlauncher-ui/tailwind.config.js` | full-read | Class dark mode and source globs; semantic HSL token colors/radii, retained platform palette, container, custom keyframes/animations and Inter stack; no plugins or penguin colors. |
| `src/penguinlauncher-ui/tests/api/client.test.ts` | full-read | 35 statically expanded cases. All 14 wrapper routes/verbs/bodies/auth and decoding; header/redirect overrides, disconnected suppression, error precedence/empty bodies, 401 concurrent invalidation, 403 retain, stale replacement session and async body recheck. |
| `src/penguinlauncher-ui/tests/api/session.test.ts` | full-read | 36 statically expanded cases. Lazy/idempotent canonical bootstrap; fragment/storage precedence, malformed/duplicate/encoded fragments, scrub-before-notify, whitespace and persisted validation, optional storage errors, scrubbing latch, generation transitions/unsubscribe and no unrelated persistence. |
| `src/penguinlauncher-ui/tests/components/AccountSelectorModal.test.tsx` | full-read | 6 statically expanded cases. Flat scroll/Escape, row/button exactly-once choice, null conflict, Close and no stale account data after unmount. |
| `src/penguinlauncher-ui/tests/components/ApiSessionGate.test.tsx` | full-read | 12 statically expanded cases. Gate announcements/dev password/invalid input clearing, disconnected no-effects, connection/unmount/StrictMode subscription cleanup, production relaunch-only, real-App protected boot/401-late responses and main initialization order. |
| `src/penguinlauncher-ui/tests/components/DarkTheme.test.tsx` | full-read | 12 statically expanded cases. Exact dark palette tokens and sage-dark pairing; parametrized flat button and platform/active badge styles; unused Card not covered. |
| `src/penguinlauncher-ui/tests/components/DialogPresentation.test.tsx` | full-read | 23 statically expanded cases. Stacked/origin/caller/fallback dialog focus, neutral bounded primitives, nested manager dismissal focus, action-scoped errors, add/capture/rename/delete/logout/switch/library callbacks and busy/details/install actions. |
| `src/penguinlauncher-ui/tests/components/GameLibrary.test.tsx` | full-read | 28 statically expanded cases. Mocked useGames with real child UI; filter/search/sort/dedupe/view/density/Linux, rescan/empty/loading/cache/error, pagination 80/+100/all, selected account/preflight/conflict launch, body/actions separation and focus restoration. |
| `src/penguinlauncher-ui/tests/components/LibraryControls.test.tsx` | full-read | 14 statically expanded cases. Metadata detail selection, sort/density and filter selected states, accessible search/view/control names, separated play/details and keyboard body, flat persistent actions and broken-image fallback. |
| `src/penguinlauncher-ui/tests/isolation.test.tsx` | full-read | 3 statically expanded cases. Sequential default fetch rejection and DOM/fetch/spies/global/fake-timer pollution then automatic cleanup characterization. |
| `src/penguinlauncher-ui/tests/setup.ts` | full-read | Jest-dom setup and before/after singleton/key/URL resets; default fetch rejects unexpected network, DOM cleanup and timers/mocks/globals restored. |
| `src/penguinlauncher-ui/tsconfig.json` | full-read | Strict ES2020/DOM bundler-resolution ESNext/react-jsx noEmit config scoped to src; unused checks off; no paths aliases. |
| `src/penguinlauncher-ui/tsconfig.test.json` | full-read | Extends base TS options with node/Vitest/jest-dom ambient types and tests plus vitest config include. |
| `src/penguinlauncher-ui/vite.config.ts` | full-read | React plugin; build empties ../PenguinLauncher/wwwroot; dev /api proxies localhost:5100; no aliases, explicit host/port or strictPort. |
| `src/penguinlauncher-ui/vitest.config.ts` | full-read | Separate React/jsdom runner, tests glob/setup, restoreMocks/unstubGlobals, api false and no empty-suite pass; no coverage/browser config. |

