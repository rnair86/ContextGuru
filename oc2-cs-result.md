CS1 fixed — `CompareToHead_InvalidSavedCommit_UnknownWithoutResolvingIt` saves `"main"` on a repo whose `main` points at HEAD and asserts Unknown, null `AheadBy`, echoed saved value, and current HEAD. Removing `!IsFullCommitId(savedCommit)` makes Git resolve `main` as an ancestor of HEAD and return Advanced with ahead_by 0, so the test fails. The `Compare` to `CompareToHead` rename is complete across src and tests and behavior-neutral.

New findings: none.

Declined: none.

Mutations:
- Delete `|| !IsFullCommitId(savedCommit)` in `HandoffGit.CompareToHead` — expect `CompareToHead_InvalidSavedCommit_UnknownWithoutResolvingIt` to fail (status Advanced, AheadBy 0 instead of Unknown/null).

Orchestrator ran the listed mutation in a detached review worktree at 04e0dad: killed (1 failed). Log: mutations-guard.log.
