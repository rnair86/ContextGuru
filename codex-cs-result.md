CS1 [Required][regression] src/ContextGuru.Core/Template/HandoffTemplate.cs:240: Trimming indentation lets a changed filename such as `Branch: main` impersonate branch metadata on platforms permitting colons. Why: A detached-HEAD handoff can falsely rank as an exact branch match and expose a filename as branch metadata. Fix: Match the unindented branch prefix before trimming its value and add a detached-HEAD regression test with that changed path.

CS2 [Required][regression] src/ContextGuru.Core/Operations/ContextOperations.cs:107: Each suggestion performs a separate SQLite read after listing the project. Why: Retrieving one of N handoffs opens N+1 database connections and concurrent overwrites can combine an old summary with a new branch. Fix: Read suggestion metadata and bodies together in one ordered query using a consistent snapshot.

CS3 [FYI][regression] tests/ContextGuru.Tests/StdioToolTests.GitRevision.cs:1: Floor-guard assertion-removal warning dismissed. Why: All 10 moved tests and their 37 assertions are preserved verbatim in the new partial file. Fix: None.

**Declined to judge**

None.

**Mutations for orchestrator**

1. `src/ContextGuru.Core/Operations/ContextOperations.cs:108` replace `StringComparison.Ordinal` with `StringComparison.OrdinalIgnoreCase`.
2. `src/ContextGuru.Core/Operations/ContextOperations.cs:116` replace `return [.. suggestions.Where(s => s.MatchesCurrentBranch), .. suggestions.Where(s => !s.MatchesCurrentBranch)];` with `return [.. suggestions.Where(s => !s.MatchesCurrentBranch), .. suggestions.Where(s => s.MatchesCurrentBranch)];`.
3. `src/ContextGuru.Core/Template/HandoffTemplate.cs:262` replace `var end = headings.Where(h => h.Line > section.Line).Select(h => h.Line).DefaultIfEmpty(lines.Length).Min();` with `var end = lines.Length;`.