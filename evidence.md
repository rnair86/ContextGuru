# Issue 73 evidence

### Run 2027-01-01T06:25:56Z
- Revision: `9b762210e93c276594cc9da1ceddb401b1482d8a` (dirty: 8 modified files, diff SHA-256 1F1C8BFB527218422A1314323FDC3C5A07AA5F7C15B9A4D6EC4D205957D8B1FA)
- Environment: local Windows, .NET 10, Release build from .worktrees/73-suggest-branch-handoffs
- Execution: `pwsh -File local/build.ps1` (restore, build, test, format check); then the 6 new suggestion tests re-run with logging; `dotnet format ContextGuru.slnx --verify-no-changes` (exit 0)
- Artifacts: `build-run1.log` (full suite: Passed 641, Failed 0), `suggestion-tests.log` (Passed 6, Failed 0), `diff.patch`
- Red proof: before implementation the Core tests failed to compile (`GetContextOutput` has no `Suggestions`) and the stdio tests failed with `KeyNotFoundException: 'suggestions'`; both observed in terminal output during TDD slices 1 and 2.

## Evidence Table

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Save older-match on main, mid+recent on other branch; checkout main; unnamed get | Returned record is recent-other (latest, unchanged); suggestions [older-match, mid-other], matches [true, false] | Returned recent-other with its Git section; suggestions exactly [older-match(main,true), mid-other(other,false)] | suggestion-tests.log; build-run1.log (StdioToolTests.Get_OnBranch_SuggestsExactBranchMatchesFirst_WithoutChangingReturnedLatest, ContextOperationsTests.Get_WithCurrentBranch...) | pass |
| AC2 | Same fixture, detached HEAD; named get | Suggestions in project order [recent-other, mid-other], no matches flagged | Exactly that order, matches [false, false] | suggestion-tests.log (Get_OnDetachedHead_SuggestionsFallBackToProjectOrder, Get_WhenCurrentBranchUnavailable_FallsBackToProjectOrder) | pass |
| AC3 | Legacy record without Git section, alongside newer record | Named get returns legacy; unnamed get returns newer; legacy suggested with branch null, matches false | Exactly that; legacy body intact | suggestion-tests.log (Get_LegacyRecordWithoutBranch_RemainsSelectableAndSuggestedWithoutBranch, Get_LegacyRecordWithoutGitSection_...) | pass |

Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0

### Run 2027-01-01T06:36:51Z (refresh after Stage 1 review fixes)
- Revision: `58d260d777e249b6e64a839a7c5d414a3ced15ef` (clean)
- Environment: local Windows, .NET 10, Release
- Execution: `pwsh -File local/build.ps1` on the pinned commit, plus explicit `dotnet format ContextGuru.slnx --verify-no-changes` (exit 0, recorded as last line of build-run2.log)
- Artifacts: `build-run2.log` (Passed 647, Failed 0; format exit line appended), `suggestion-tests.log`, `diff.patch`
- Affected scenarios AC1-AC3 rerun by the full suite unchanged in expectation; CS6 assertion added for suggestion summary/updated_at/source_agent.

### Run 2027-01-01T06:46:24Z (refresh after re-review round 1 fixes)
- Revision: `288ca6cc26c35253ea397a94a6465f2074fb7858` (clean)
- Environment: local Windows, .NET 10, Release
- Execution: `pwsh -File local/build.ps1` on the pinned commit, plus explicit `dotnet format ContextGuru.slnx --verify-no-changes` (exit 0, recorded as last line of build-run3.log)
- Artifacts: `build-run3.log` (Passed 647, Failed 0)
- Changes since previous run are test-file moves plus two Optional helper refactors (SectionLines reuse in ValidateLinksSection, FindGit in HandoffGit); all AC scenarios rerun unchanged by the full suite.
Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0

### Run 2027-01-01T07:01:11Z (refresh after external Codex review fixes)
- Revision: `65c0b2af541f4389a7ffa3fec60adc3a10ae1223` (clean)
- Environment: local Windows, .NET 10, Release
- Execution: `pwsh -File local/build.ps1` on the pinned commit, plus explicit format verify (exit 0, last line of build-run4.log)
- Artifacts: `build-run4.log` (Passed 649, Failed 0), `mutations.log` (orchestrator ran the 3 mutations listed by external CS in a detached review worktree at this SHA: baseline 116 passed; each mutation killed by 1 failing test; worktree removed cleanly)
Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0

### Run 2027-01-01T07:10:01Z (refresh after external re-review fixes)
- Revision: `b2697ca49d64b658907daac0ca92ac789b66dcb2` (clean)
- Environment: local Windows, .NET 10, Release
- Execution: `pwsh -File local/build.ps1` on the pinned commit, plus explicit format verify (exit 0, last line of build-run5.log)
- Artifacts: `build-run5.log` (Passed 649, Failed 0), `mutations2.log` (3 store mutations listed by external CS re-review, each killed by the strengthened ListWithBodies test; baseline 25 passed; review worktree removed)
Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0

### Run 2027-01-01T07:15:52Z (refresh after ST4 tie-break fix)
- Revision: `a9724e437f2c0c09ee389c5777dfde3702930160` (clean)
- Environment: local Windows, .NET 10, Release
- Execution: `pwsh -File local/build.ps1` on the pinned commit, plus explicit format verify (exit 0, last line of build-run6.log)
- Artifacts: `build-run6.log` (Passed 649, Failed 0), `mutations3.log` (removing `id DESC` from ListWithBodies killed by strengthened test after dropping contexts_latest; baseline 25 passed)
Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0
