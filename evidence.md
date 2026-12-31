# Proof Evidence: Issue #70 Capture the Git revision on handoff save

## Verification Context

### Run 2026-12-31T17:07:00Z
- Revision: `4689cda163e1603d9f4588fefe0c061ab5c5c943` (clean)
- Environment: local Windows, .NET 10.0.16, PowerShell 7+, isolated temporary directories and SQLite databases
- Execution: `pwsh -File local/build.ps1` (580/580 passed, 0 warnings, 0 errors, format clean); focused live MCP stdio run saving detailed log to `2026-12-31T170700Z/stdio-git-revision-tests.log`; commit and exit code recorded in `2026-12-31T170700Z/meta.txt`
- Artifacts:
  - `C:\Users\rohit\.t3\userdata\providers\antigravity\61eb22142a9ded8ad2b2fbee224cf31ea25c7b1af74486583069b6ba610551f1\antigravity-acp\brain\13a16603-f896-4158-8a0e-cc1635ffab9f\proof\70\2026-12-31T170700Z\local-build.log`
  - `C:\Users\rohit\.t3\userdata\providers\antigravity\61eb22142a9ded8ad2b2fbee224cf31ea25c7b1af74486583069b6ba610551f1\antigravity-acp\brain\13a16603-f896-4158-8a0e-cc1635ffab9f\proof\70\2026-12-31T170700Z\stdio-git-revision-tests.log`
  - `C:\Users\rohit\.t3\userdata\providers\antigravity\61eb22142a9ded8ad2b2fbee224cf31ea25c7b1af74486583069b6ba610551f1\antigravity-acp\brain\13a16603-f896-4158-8a0e-cc1635ffab9f\proof\70\2026-12-31T170700Z\meta.txt`

## Evidence Table

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Save/get round trip on a Git branch | Full commit ID and branch name preserved in `## Git revision (v1)` section; `warning` is `null` | `SaveAndGet_OnGitBranch_PreservesFullCommitAndBranch` passed | `2026-12-31T170700Z/stdio-git-revision-tests.log` (Run 2026-12-31T17:07:00Z) | pass |
| AC1 (Unicode) | Save/get on non-ASCII branch (`feature/é日`) | UTF-8 branch name preserved without code-page corruption | `SaveAndGet_OnNonAsciiGitBranch_PreservesBranch` passed | `2026-12-31T170700Z/stdio-git-revision-tests.log` (Run 2026-12-31T17:07:00Z) | pass |
| AC1 (Env isolation) | Save/get with `GIT_DIR` pointing at another repo | Records resolved project's commit, ignoring inherited `GIT_DIR` | `SaveAndGet_WhenGitDirPointsToOtherRepo_RecordsResolvedProjectCommit` passed | `2026-12-31T170700Z/stdio-git-revision-tests.log` (Run 2026-12-31T17:07:00Z) | pass |
| AC2 | Save/get when Git is unavailable (`PATH` lacks `git`) | Save succeeds cleanly without `## Git revision (v1)` metadata; `warning` is `null` | `SaveAndGet_WhenGitUnavailable_SucceedsWithoutMetadata` passed | `2026-12-31T170700Z/stdio-git-revision-tests.log` (Run 2026-12-31T17:07:00Z) | pass |
| AC3 | Save/get on detached `HEAD` | Records only the full commit ID and omits `- Branch:` | `SaveAndGet_OnDetachedHead_RecordsOnlyCommit` passed | `2026-12-31T170700Z/stdio-git-revision-tests.log` (Run 2026-12-31T17:07:00Z) | pass |
| Overflow | Save when appending metadata would exceed 20,000 chars | Section omitted, save succeeds, `warning` returned | `SaveAndGet_WhenGitRevisionOverflowsBodyLimit_OmitsMetadataWithWarning` passed | `2026-12-31T170700Z/stdio-git-revision-tests.log` (Run 2026-12-31T17:07:00Z) | pass |
| Reserved section | Caller supplies `## Git revision (v1)` | Rejected with validation error mentioning reserved heading | `Save_WithCallerReservedGitRevisionHeading_ReturnsError` passed | `2026-12-31T170700Z/stdio-git-revision-tests.log` (Run 2026-12-31T17:07:00Z) | pass |
| Full build | `pwsh -File local/build.ps1` | Restore, build (0 warnings/errors), 580/580 tests, format verify pass | 580/580 passed, 0 warnings, 0 errors, exit 0 | `2026-12-31T170700Z/local-build.log` + `meta.txt` (Run 2026-12-31T17:07:00Z) | pass |

## Verification Verdict

Verification: Verified
Passed: 8 | Failed: 0 | Not run: 0
