ST1 [Optional][regression] src/ContextGuru.Core/Operations/OperationOutcome.cs:50: `GetContextOutput` keeps a non-nullable `GitDrift` beside nullable `Found`, so ContextOperations.cs:87 fabricates `GitRevisionDrift(Unknown, null, null, null)` for a not-found result that ContextTools never reads. Why: the placeholder encodes an impossible state and leaves unclear which fields only apply to a found handoff. Fix: move `GitDrift` onto `FoundContext` (or make it nullable) so not-found carries no drift.

ST2 [Optional][regression] src/ContextGuru.Core/Projects/IGitRevisionReader.cs:25: `Compare` does not reveal what it compares against what. Why: the name hides that it compares a saved commit with current HEAD and returns drift. Fix: rename it to `CompareToHead` or `ReadDrift`.

ST3 [Optional][regression] tests/ContextGuru.Tests/StdioToolTests.Drift.cs:7: `CommitDriftFile` duplicates `CommitNewFile` at tests/ContextGuru.Tests/HandoffGitTests.cs:108 verbatim. Why: the same git commit helper now lives in two copies that must change together. Fix: extract one shared helper (along with the already duplicated `RunGit`) and call it from both tests.

ST4 [FYI][regression] AGENTS.md:50: the testing note still says 325 tests while this change adds 16, and AGENTS.md:115 still says only saving runs `HandoffGit` git calls now that `get_context` also runs `Compare`. Why: repo guidance drifts from the actual test count and git-call behavior. Fix: refresh both notes.

**Declined to judge**: None.
