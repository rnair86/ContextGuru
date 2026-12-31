# Verification Evidence: Issue #71

## Verification Context

### Run 2026-12-31T19:16:00Z
- Revision: `14db6c55f513cea41771d07ee3ff5b704340f366` (clean, superseded by Run 2026-12-31T19:38:00Z)
- Environment: local (Windows, .NET 10.0.16, Release build, temporary SQLite DB and temp Git repositories)
- Artifacts: `2026-12-31T191600Z/local-build.log`, `2026-12-31T191600Z/stdio-tool-tests.log`

### Run 2026-12-31T19:28:00Z
- Revision: `fb64fb22853fee1139fb75a4b4a73c94dcc4905d` (clean, superseded by Run 2026-12-31T19:38:00Z)
- Environment: local (Windows, .NET 10.0.16, Release build, temporary SQLite DB and temp Git repositories)
- Artifacts: `2026-12-31T192800Z/local-build.log`, `2026-12-31T192800Z/stdio-tool-tests.log`

### Run 2026-12-31T19:38:00Z
- Revision: `1c20c52ec909cb03a25ca0e1f551964967788a3c` (clean)
- Environment: local (Windows, .NET 10.0.16, Release build, temporary SQLite DB and temp Git repositories)
- Execution:
  - `pwsh -File local/build.ps1` (restore, build with 0 warnings/errors, 611/611 tests passed, `dotnet format --verify-no-changes` clean)
  - `dotnet test tests/ContextGuru.Tests -c Release --no-build --logger "console;verbosity=normal" --filter "FullyQualifiedName~StdioToolTests.SaveAndGet_OnGitBranch_PreservesFullCommitAndBranch|FullyQualifiedName~StdioToolTests.SaveAndGet_WithStagedUnstagedUntrackedRenamedAndIgnored_DeduplicatesAndTracksRenameEndpoints|FullyQualifiedName~StdioToolTests.SaveAndGet_WhenGitStatusFails_ReportsUnknownRatherThanClean|FullyQualifiedName~StdioToolTests.SaveAndGet_WithSpacesAndUnicodeChangedPath_SurvivesRoundTrip"`
- Artifacts:
  - `2026-12-31T193800Z/local-build.log`
  - `2026-12-31T193800Z/stdio-tool-tests.log`

## Evidence Table

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Representative fixture with staged+unstaged `file.txt`, rename `old.txt` -> `new.txt`, untracked `untracked.txt`, and ignored `ignored.log` | `file.txt` appears once; both rename endpoints (`old.txt`, `new.txt`) and `untracked.txt` appear; `ignored.log` and its contents are excluded | `SaveAndGet_WithStagedUnstagedUntrackedRenamedAndIgnored_DeduplicatesAndTracksRenameEndpoints` passed (6 s) over live stdio MCP | `2026-12-31T193800Z/stdio-tool-tests.log` (Run 2026-12-31T19:38:00Z) | pass |
| AC2 | Corrupt `.git/index` causes `git status` to fail while `HEAD` still resolves | Reports `- Changed paths: unknown` rather than `- Changed paths: none` | `SaveAndGet_WhenGitStatusFails_ReportsUnknownRatherThanClean` passed (5 s) over live stdio MCP | `2026-12-31T193800Z/stdio-tool-tests.log` (Run 2026-12-31T19:38:00Z) | pass |
| AC3 | Path with spaces and Unicode (`docs/café notes 日.txt`) | Survives `save_context` -> `get_context` round trip verbatim | `SaveAndGet_WithSpacesAndUnicodeChangedPath_SurvivesRoundTrip` passed (5 s) over live stdio MCP | `2026-12-31T193800Z/stdio-tool-tests.log` (Run 2026-12-31T19:38:00Z) | pass |
| Clean repo | Clean working tree on `main` | Reports `- Changed paths: none` alongside commit and branch | `SaveAndGet_OnGitBranch_PreservesFullCommitAndBranch` passed (4 s) over live stdio MCP | `2026-12-31T193800Z/stdio-tool-tests.log` (Run 2026-12-31T19:38:00Z) | pass |
| Full build/test/format | `pwsh -File local/build.ps1` | 0 warnings, 0 errors, all tests pass, format check passes | Build succeeded (0 warnings, 0 errors), 611/611 passed, format check passed | `2026-12-31T193800Z/local-build.log` (Run 2026-12-31T19:38:00Z) | pass |

## Verification Verdict

Verification: Verified
Passed: 5 | Failed: 0 | Not run: 0
