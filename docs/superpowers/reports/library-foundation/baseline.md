# Library foundation baseline

Worktree: `.worktrees/library-foundation`; branch `feature/library-foundation`.
Before production edits at `e57d94a`, source identical to `c0c2de3`.
Spec and plan approved in chat; implementation authorized afterward.

| Working directory | Exact command | Result |
| --- | --- | --- |
| Worktree root | `dotnet restore PenguinLauncher.sln` | Exit 0 |
| UI (`src/penguinlauncher-ui`) | `npm ci --ignore-scripts` | Exit 0; 277 packages; nine existing advisories (3 moderate, 6 high), existing whatwg-encoding deprecation |
| Worktree root | `dotnet test PenguinLauncher.sln --configuration Release --verbosity minimal` | Exit 0; 355 passed, zero failed/skipped |
| UI | `npm test -- --reporter=dot` | Exit 0; 169 passed across nine files |
| UI | `npm run typecheck` | Exit 0 |
| UI | `npm run build` | Exit 0; 1,988 modules |
| Worktree root | `dotnet build PenguinLauncher.sln --configuration Release --verbosity minimal` | Exit 0; zero warnings/errors |
| Worktree root | `dotnet format PenguinLauncher.sln --verify-no-changes --verbosity minimal` | Exit 2; 165 existing WHITESPACE diagnostics |
| Worktree root | `git diff --check` | Exit 0 after generated artifact formatting restoration |

Build-only differences were investigated before restoration: CRLF/orphan CR
in HTML and five blank-line spaces in generated JS. Normalized contents equaled
HEAD before restoring committed artifact bytes and refreshing the index. CSS
was byte-equivalent. No production behavior changed during baseline preparation.

There is no configured ESLint or browser E2E runner. These results establish a
baseline, not complete online-library support, security, or release readiness.
No native app, real game, account capture/swap, or vendor sign-in was run.
