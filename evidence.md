# Issue 74 evidence

### Run 2027-01-01T19:39:01Z
- Revision: `d06ace25bf1f14466eb4089eacb4df609170aaea` (dirty: 12 modified files + untracked StdioToolTests.Drift.cs; tracked-diff SHA-256 29CD64D88A8A43BFA8809E0180077D9AE1D71A6E056F9A870B3A43B5687BC7DA)
- Environment: local Windows, .NET 10, Release build from .worktrees/74-report-git-drift-on-resume
- Execution: `dotnet format ContextGuru.slnx`, then `pwsh -File local/build.ps1` (restore, build, test, format check); 16 drift tests re-run with logging; explicit format verify exit 0 (last line of build-run1.log)
- Artifacts: `build-run1.log` (Passed 665, Failed 0), `drift-tests.log` (Passed 16, Failed 0), `diff.patch`
- Red proof: slice 1 tests failed to compile (no `GitRevisionDrift`); slice 2 Compare tests failed 6/7 against the Unknown stub; slice 3 stdio tests failed with KeyNotFoundException `git_drift`. All observed in terminal output during TDD.

## Evidence Table

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Handoff saved at C1, two more commits, unnamed get | git_drift advanced ahead_by 2, returned record unchanged | advanced, ahead_by 2, saved/current commits correct, body still shows saved commit | drift-tests.log (Get_AfterTwoMoreCommits_ReportsAdvancedByTwo, Compare_TwoDescendantCommits_AdvancedByTwo) | pass |
| AC2 | No common history (orphan root) / missing saved object; get | git_drift unknown, ahead_by null | unknown in both cases, current HEAD still reported where readable | drift-tests.log (Get_WithNoCommonHistory_ReportsUnknownDrift, Compare_MissingSavedCommit_UnknownWithCurrentHead) | pass |
| AC3 | Equal commits on different branch; get | git_drift unchanged, ahead_by null | unchanged, saved == current | drift-tests.log (Get_EqualCommitsOnOtherBranch_ReportsUnchangedDrift, Compare_EqualCommits_UnchangedEvenOnDifferentBranch) | pass |

Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0

### Run 2027-01-01T19:50:19Z (refresh on clean pinned commit)
- Revision: `ccda47dccdd93c5aa106889e6c4cc3af1829a309` (clean)
- Environment: local Windows, .NET 10, Release
- Execution: `pwsh -File local/build.ps1` on the pinned commit, plus explicit format verify (exit 0, last line of build-run2.log)
- Artifacts: `build-run2.log` (Passed 665, Failed 0), `drift-tests.log`
Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0

### Run 2027-01-01T20:06:29Z (final, after external review fixes)
- Revision: `04e0dad4df16fcffb0bd1db3e0fc37dc974dfffa` (clean)
- Environment: local Windows, .NET 10, Release
- Execution: `pwsh -File local/build.ps1` on the pinned commit, explicit format verify (exit 0, last line of build-run3.log), drift tests re-run into regenerated `drift-tests.log` (17 passed)
- Artifacts: `build-run3.log` (Passed 666, Failed 0), `drift-tests.log`, `mutations.log` (3 external-CS mutations each killed in detached review worktree; baseline 140 passed)
Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0

### Run 2027-01-01T20:28:45Z (final pinned commit)
- Revision: `872134455c59030988c89fc4d334e79c8eeba98c` (clean)
- Environment: local Windows, .NET 10, Release
- Execution: `pwsh -File local/build.ps1` on the pinned commit, explicit format verify (exit 0, last line of build-run4.log), drift tests regenerated into `drift-tests.log` (17 passed)
- Artifacts: `build-run4.log` (Passed 666, Failed 0), `drift-tests.log`, `mutations.log`, `mutations-guard.log`
Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0
