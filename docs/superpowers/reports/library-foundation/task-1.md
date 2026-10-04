# Task 1: immutable facts and ownership projection

Implemented on `feature/library-foundation` from task base `e57d94a` in
`.worktrees/library-foundation`. Task scope is the new facts/API records, pure
projection, additive `Game` fields, and backend regressions. Storage, discovery,
DI, endpoints, launch-policy integration, and UI behavior remain later tasks.

## Changes

- `Models/Library/LibraryModels.cs`: the shared records, immutable fact arrays,
  three evidence/status/binding enums, and `LibraryDocument.Empty` (schema 1,
  revision 0, migration false). `LibraryGame.PlatformGameId` preserves original
  platform metadata independently of its internal key, per the controller's
  preflight ruling.
- `Models/Library/LibraryApiModels.cs`: the agreed API records plus
  `LibrarySources` and `LibraryOperationStates` string constants.
- `Services/Library/LibraryProjectionService.cs`: deterministic exact-key cards,
  eligible membership/profile/binding/subject checks, displayable disconnected
  memberships that cannot auto-select, health-derived staleness, conservative
  actions, and detached owner lists. Inferred hints never become owners.
- `Models/Game.cs`: additive installation status, immutable memberships,
  `CanPlay`, and `CanInstall`; existing constructor and fields preserved.
  Legacy constructor status follows its `IsInstalled` parameter and has no
  memberships; a legacy known install with a path/URI can play.
- `Library/LibraryProjectionTests.cs` and `Models/JsonContractTests.cs`:
  synthetic regression and compatibility cases; no mocks, vendor/session data,
  process manipulation, or real launches.

The controller approved an additive `LibraryProjectionException` deriving from
`InvalidOperationException`, with `LibraryError Error` code `invalid_identity`
and fixed message `Library identity is invalid.`. Empty/ambiguous public IDs and
duplicate game keys fail safely. Product IDs, subjects, binding IDs, and public
IDs use exact case; app account IDs retain case-insensitive matching.

## TDD evidence

Root working directory unless otherwise indicated.

1. `dotnet test tests/PenguinLauncher.Tests --filter FullyQualifiedName~LibraryProjectionTests --verbosity minimal`
   exited 1 before named library types existed: CS0234/CS0246 for library
   namespaces, `GameKey`, `LibraryGame`, and `LibraryProjectionService`. This is
   contract RED, not behavioral proof.
2. After minimal compiling records, additive properties, and an empty projection
   stub, `dotnet test tests/PenguinLauncher.Tests --filter "FullyQualifiedName~LibraryProjectionTests|FullyQualifiedName~JsonContractTests" --verbosity minimal`
   exited 1: **2 failed, 4 passed**. `InferredHintsDoNotBecomeOwners` failed with
   `Assert.Single() Failure: The collection was empty`; the game DTO test failed
   `Assert.True`, expected true / actual false for its legacy install's action.
   These prove missing actual projection/default behavior after compilation.
3. Minimal installed-card projection and legacy play default: the same combined
   command exited 0, **6 passed**, zero failed/skipped.
4. Ownership/action/identity edge tests were added before their implementation.
   The same command exited 1, **9 failed, 22 passed**. Failures:
   `AccountIdsRetainCaseInsensitiveMatching`, the validated NotInstalled install
   action row, `DisconnectedOwnerCannotAutoSelect`,
   `RemovingMembershipKeepsInstallation`,
   `ValidatedLocalCacheIsEligibleWithoutPromotingEvidence`,
   `FailedOrInterruptedAttemptMarksRetainedMembershipStale`,
   `TwoOwnersProduceOneCard`,
   `ProjectionDoesNotMutateInputsOrShareMutableOwnerLists`, and
   `ConflictingPublicIdsAreRejected`. Missing owners/membership facts returned
   empty collections; the install action returned false; collision rejection
   threw no exception.
5. Eligible projection implemented: combined command exited 0, **31 passed**.
6. Additional characterization for exact binding/subject case, duplicate/empty
   identities, missing observations, deterministic order, JSON evidence, and old
   JSON deserialization: combined command exited 0, **40 passed**.

Already-correct basic exact-key separation, missing/wrong-platform exclusions,
unknown-install safety, and original platform metadata were passing
characterizations. Correct code was not broken to manufacture RED.

## Full verification

| Working directory | Command | Observed result |
| --- | --- | --- |
| Root | `dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal` | Exit 0; 391 passed, zero failed/skipped (baseline 355) |
| UI | `npm test -- --reporter=dot` | Exit 0; 169 passed in nine files |
| UI | `npm run typecheck` | Exit 0 |
| UI | `npm run build` | Exit 0; 1,988 modules, unchanged bundle names |
| Root | `dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal` | Exit 0; zero warnings/errors |
| Root | `dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal` | Native exit 2; 165 WHITESPACE diagnostics, matching baseline |
| Root | changed-file formatter command below | Exit 0; no diagnostics |
| Root | `git diff --exit-code -- src/PenguinLauncher/wwwroot` after restoration | Exit 0 |
| Root | `git diff --check` after restoration | Exit 0 |

Changed-file formatter command:

```powershell
dotnet format PenguinLauncher.sln --verify-no-changes --include src/PenguinLauncher/Models/Library/LibraryModels.cs src/PenguinLauncher/Models/Library/LibraryApiModels.cs src/PenguinLauncher/Services/Library/LibraryProjectionService.cs src/PenguinLauncher/Models/Game.cs tests/PenguinLauncher.Tests/Library/LibraryProjectionTests.cs tests/PenguinLauncher.Tests/Models/JsonContractTests.cs --verbosity minimal
```

Full formatter stderr surfaced as shell exit 1 on the first direct invocation;
a captured invocation checked native `$LASTEXITCODE` explicitly: 2. Regex over
PowerShell's line-wrapped output counted 165 WHITESPACE diagnostics. No unrelated
source formatting was changed. See [baseline.md](baseline.md) for the original
355/169 suite counts, formatter failures, and nine existing npm advisories.

## Generated build drift

`npm run build` reproduced the baseline's generated-only differences: HTML CRLF
and one orphan CR, plus five space-only lines inside generated JS CSS strings.
Before restoring anything, read-only comparisons showed `HtmlEquivalent: true`
after removing CR, and `JsEquivalent: true` after removing CR and spaces on empty
lines; both compared with HEAD text. The JS diff independently showed just five
blank-line differences. `apply_patch` restored the committed generated contents;
`git diff --exit-code -- src/PenguinLauncher/wwwroot` then returned 0. No bundles
are included in this task's commit. Initial build drift caused `git diff --check`
to report generated trailing whitespace; its final rerun is clean.

## Self-review and limits

- All stored fact fields are immutable records/value/string fields; document
  collections and membership DTO collections are `ImmutableArray<T>`. Projection
  does not mutate facts or input accounts. Compatibility `Game` owner lists are
  newly allocated per projection, so consumer mutation does not leak back.
- GameKey equality preserves opaque product case/platform; deterministic sorting
  does not deduplicate display names. Metadata/public IDs pass through unchanged.
- Inferred records remain in the document, but are excluded from owners and
  membership DTOs. Eligible evidence still requires an existing same-platform
  profile and exact subject/binding/key association. Case-insensitive profile
  comparison returns the existing profile's canonical app ID.
- Known Installed plus path/URI can play; only known NotInstalled plus eligible
  membership, nonempty URI, and validated install action can install. Unknown
  enables neither. Removing membership leaves installation facts/card intact.
- Disconnection and retained failure/interruption codes mark memberships stale;
  disconnection disables auto-selection. A failure does not erase cached facts.
- JSON tests preserve all legacy fields, camelCase/string enums, independent
  original platform ID, old-payload deserialization, and additive evidence fields.
- Complete document invariant validation (schema, timestamp UTC, duplicate
  binding/installation/membership tuples, generations, etc.) belongs to Task 2's
  store boundary. Projection defensively rejects ambiguous card identities and
  excludes mismatched evidence; it otherwise consumes well-formed snapshots.
- No production provider, DI registration, endpoint, store, scanner, UI, or
  launch mechanics were implemented here. Controller performs independent review
  and any required fix/re-review before advancing.

Remaining concerns: the pre-existing 165 formatter diagnostics and nine npm
advisories remain unchanged. No new known task defect was identified in self-review.
