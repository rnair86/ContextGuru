# Issue #75 - evidence

Head: `72b06a16eb2343acddde3b3a00a8951fd7e5b857` (feat/75-flag-changed-deleted-files, base origin/main 4690d35)
Full build: `pwsh -File local/build.ps1` exit 0 - restore, build (0 warnings), **697 passed / 0 failed**, format verify exit 0. Log: [build-final.log](build-final.log)
Targeted: StdioToolTests + CompareFiles/ClassifyWorktree/changed-paths parser tests - **90 passed / 0 failed**. Log: [filechanges-tests.log](filechanges-tests.log)

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Save with dirty keep-mod.txt+keep-del.txt baseline, commit the modification and deletion (+ unrelated change), get | modified=[keep-mod.txt], deleted=[keep-del.txt] separately, unrelated excluded, body unchanged | file_changes known, modified/deleted split, unrelated absent; drift advanced alongside | [filechanges-tests.log](filechanges-tests.log) - `Get_AfterCommittedModificationAndDeletion_ReportsFileChangesSeparately` | pass |
| AC2 | Invalid/blocked: saved baseline unknown, invalid saved commit values, missing/truncated baseline, diff overflow | status unknown, empty lists | unknown in all cases; overflow and unknown diff letters fail closed | [filechanges-tests.log](filechanges-tests.log) - `Get_WithUnknownBaseline_ReportsUnknownFileChanges`, `CompareFiles_InvalidSavedCommit_ReturnsUnknown`, `CompareFiles_DiffOverflow_ReturnsUnknown` | pass |
| AC3 | Boundary: only unrelated paths change/commit; repeat get twice | empty lists, identical repeat result | known with all lists empty, second get identical | [filechanges-tests.log](filechanges-tests.log) - `Get_WithOnlyUnrelatedChanges_ReportsNoFileChangesRepeatedly` | pass |

Extra behavior pinned by unit tests: committed rename either-endpoint, committed copy destination = modified, committed add = modified, commit-diff precedence over worktree dirt, staged deletion = deleted, worktree-only dirty = uncertain, worktree copy destination = uncertain (direct classifier test; git status C emission is config-dependent), empty `none` baseline = known empty without consulting Git.

Reviews: Stage 1 self-review (Medium, own subagents) - Request changes (SP1/SP2/CS1/CS2 Required) -> fixed -> Approve all axes (SP4/CS4/ST5/ST7 Nits fixed). Stage 2 external (OpenCode, DeepSeek V4.1 Flash high, 3 axes in herdr panes, panes closed after) - SP Approve, ST Approve (ST1 Optional factory dedup, fixed), CS Request changes (CS1/CS2 surviving mutants) -> fixed -> delta re-review Approve all axes, both mutants killed. Details: [mutations.log](mutations.log), [oc-cs-result.txt](oc-cs-result.txt), [oc-cs2-result.txt](oc-cs2-result.txt), [oc-sp-result.txt](oc-sp-result.txt), [oc-st-result.txt](oc-st-result.txt).

Verification: **Verified - Passed 3, Failed 0, Not run 0.**
