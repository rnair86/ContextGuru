# Issue #77 - evidence

Head: `56d16f0964761883bba5089eed01c623c2347531` (feat/77-show-handoff-terminal, base origin/main 1a242c9)
Full build: `pwsh -File local/build.ps1` exit 0 - restore, build (0 warnings), **714 passed / 0 failed**, format verify exit 0. Log: [build-final.log](build-final.log)
Targeted: ServerHostTests (24 tests incl. 10 show tests) - **24 passed / 0 failed**. Log: [serverhost-tests.log](serverhost-tests.log)

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Two handoffs seeded; run `contextguru handoffs --show older-handoff` in project | named handoff prints its content | header `older-handoff  -  2026-01-02 03:04:05`, summary line, body between matching `<<<HANDOFF <id> BEGIN>>>` / `END>>>` markers; newer handoff's name, summary, and body absent | [serverhost-tests.log](serverhost-tests.log) - `Show_WithName_PrintsHeaderSummaryAndDelimitedBody` | pass |
| AC2 | Missing name; omitted name on empty project; newer schema (v99) database | missing lookup exits nonzero, error on stderr, empty stdout | exit 1 in all three: `No handoff named 'missing-handoff' found.`, `No handoffs found.`, and `schema is version 99` on stderr with stdout empty | [serverhost-tests.log](serverhost-tests.log) - `Show_WithMissingName_ExitsOneWithErrorOnStderr`, `Show_WithOmittedNameAndNoHandoffs_ExitsOneWithErrorOnStderr`, `Show_WithNewerSchema_ExitsOneWithErrorOnStderr` | pass |
| AC3 | Two handoffs seeded; run `contextguru handoffs --show` with no name | omitted argument selects the latest | `newer-handoff  claude  2026-01-03 04:05:06` header, its summary and body; older handoff absent | [serverhost-tests.log](serverhost-tests.log) - `Show_WithOmittedName_PrintsLatest` | pass |

Extra pinned behavior: stored ESC/BEL/U+202E/newline in name, source agent, summary, and body are replaced with spaces in the header, summary, and error text, while body newlines and tabs and the random-id delimiters are kept (`Show_WithControlCharacters_SanitizesSummaryAndBody`, mutant-killed; `Show_WithControlName_ExitsOneWithCleanStderr`). Wrong forms (`show`, `handoffs show <name>`, extra arguments) print usage naming `handoffs --show` to stderr and exit 2. Show output is UTF-8, like list. `agent_instructions` and suggestions are never printed.

Reviews: Stage 1 self-review (review-diff, Low: Spec + Quality). Round 1 at 631ad06: Spec Approve (no findings); Quality Approve with QA1 Nit (unsanitized show error text), QA2 Nit (show header sanitizing untested), QA3 Optional (GetAsync builds discarded suggestions). QA1/QA2 fixed in 56d16f0 (QA1 red first: ESC at stderr pos 9; QA2 header assert mutant-killed, see [mutations.log](mutations.log)). QA3 rejected: the ticket says through GetAsync, and skipping suggestions needs a Core API change out of scope for 2 points. Round 2 delta re-review: Spec Approve, Quality Approve, no findings. No external review: 2 story points = Low, per work-issue Stage 2 applies only to Medium/High.

Command form note: the user first picked `handoffs show [name]`, implementation slices landed on that form, then changed to `handoffs --show [name]` to pair with `--list` and `--agent`; the rename slice went red first (all 9 show tests failed on the old form) and green after (see [mutations.log](mutations.log)).

Verification: **Verified - Passed 3, Failed 0, Not run 0.**
