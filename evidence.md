# Issue #76 - evidence

Head: `e70c69ba9185b27f3c1b6e051b00d82f8aabb817` (feat/76-list-handoffs-terminal, base origin/main 9d976a4)
Full build: `pwsh -File local/build.ps1` exit 0 - restore, build (0 warnings), **704 passed / 0 failed**, format verify exit 0. Log: [build-final.log](build-final.log)
Targeted: ServerHostTests (14 tests incl. 5 list tests) - **14 passed / 0 failed**. Log: [serverhost-tests.log](serverhost-tests.log)

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Two handoffs for cwd project + one for another project seeded; run `contextguru handoffs --list` in project | only current-project metadata, newest first, no bodies | exact lines `newer-handoff  claude  2026-01-03 04:05:06  Newer summary` then older with `-` agent; other-project and body secrets absent | [serverhost-tests.log](serverhost-tests.log) - `List_WithSavedHandoffs_PrintsNewestFirstMetadataWithoutBodies_AndOnlyCurrentProject` | pass |
| AC2 | Unreadable store: newer schema (v99) and v1 database with no contexts table | nonzero exit, error on stderr, empty stdout | exit 1, stderr carries schema/table error, stdout empty in both cases | [serverhost-tests.log](serverhost-tests.log) - `List_WithNewerSchema_ExitsNonzeroWithErrorOnStderr`, `List_WithMissingContextsTable_ExitsOneWithErrorOnStderr` | pass |
| AC3 | Fresh database, empty project, run `contextguru handoffs --list` | exit 0 with empty state | exit 0, stdout `No handoffs found.` | [serverhost-tests.log](serverhost-tests.log) - `List_WithEmptyProject_ExitsZeroWithEmptyState` | pass |

Extra pinned behavior: stored ESC/BEL/U+202E/newline in name, agent, and summary are replaced with spaces at the print boundary (single sanitized line out); list output is UTF-8; the old bare `contextguru list` form and `contextguru handoffs` without `--list` both print usage to stderr and exit 2 (`BareListForm_PrintsUsageToStderr_ExitCode2`, `HandoffsWithoutListFlag_PrintsUsageToStderr_ExitCode2`).

Rename note: the command was renamed from `contextguru list` to `contextguru handoffs --list` (matching the existing `agents --list` shape) in e70c69b after review. Red first: the 5 renamed list tests plus the 2 new rejection tests failed with exit 2 against the old pattern (7 failed / 7 passed); green after the rename.

Reviews: Stage 1 self-review (review-diff, Low: Spec + Quality). Round 1: Request changes (QA1 unguarded store failure, QA2 terminal escape sanitizing, QA3 missing-table test, QA4 exact-line asserts; SP1 docs timestamp, SP2 = QA1). Fixed in 02207ad. Round 2: Spec PASS; QA1/QA3/QA4 fixed, QA5/QA6 Low non-blocking (rune-wide format sanitizing + bidi/name test coverage) fixed in 0b2b07c and mutant-verified (see [mutations.log](mutations.log)). No external review: 2 story points = Low, per work-issue Stage 2 applies only to Medium/High.

Verification: **Verified - Passed 3, Failed 0, Not run 0.**
