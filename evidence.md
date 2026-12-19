# Evidence: Issue #46 Add Antigravity install and uninstall

## Verification Context

### Run 2026-12-19T18:04:00Z (initial CLI probe, unaffected by test-only commit 315170a)
- Revision: `16f4e3713c19f537b82a00737939245e961c5158` (pre-commit snapshot matching diff SHA-256 `a7134393df622c3ae3510fb70851ad05e384063b6686f95e64a44033676d0c04`)
- Environment: local Windows, .NET 10 Release build
- Execution: `ContextGuru.exe install --agent nope` (exit 2, stderr `Usage: contextguru install|uninstall --agent claude|codex|cursor|antigravity`)
- Artifacts:
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T180400Z\cli-usage-stderr.log`
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T180400Z\cli-usage-exit.log`

### Run 2026-12-19T18:17:00Z (live agy --add-dir probe, unaffected by test-only commit 315170a)
- Revision: `16f4e3713c19f537b82a00737939245e961c5158` (same product code as `315170a`)
- Environment: local Windows, `agy` 1.6.1, read-only `--no-server --add-dir` probe against scratch folder holding the exact rendered `cg-*/SKILL.md` files
- Execution: `agy --no-server --add-dir <scratch>\agy-probe --print-timeout 60s -p "Do not run any tools. From your Available skills list, list the exact paths for every skill starting with cg-."` (exit 0; note: real config hash was not compared because `Get-FileHash` is unavailable in PS 5.1)
- Artifacts:
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T181700Z\agy-add-dir-probe.log`
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T181700Z\agy-add-dir-meta.log`

### Run 2026-12-19T18:25:00Z (full verification after CS1 test fix)
- Revision: `315170a5a6bb5a38f505c5202e999c6d84b38266` (clean commit containing CS1 fix)
- Environment: local Windows, .NET 10 Release build, isolated `TempDir` per test; real user config untouched
- Execution:
  - `dotnet build ContextGuru.slnx -c Release --no-restore` (exit 0, 0 errors, 4 pre-existing NU1903 warnings on System.Text.Json 11.0.0)
  - `dotnet test ContextGuru.slnx -c Release --no-build` (exit 0, 381/381 passed)
  - `dotnet format ContextGuru.slnx --verify-no-changes --no-restore` (exit 0)
  - `dotnet test tests/ContextGuru.Tests -c Release --no-build --filter "FullyQualifiedName~InstallerTests|FullyQualifiedName~TemplateTests" --logger "console;verbosity=normal"` (exit 0, 242/242 passed)
- Artifacts:
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T182500Z\dotnet-build.log`
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T182500Z\dotnet-test-full.log`
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T182500Z\dotnet-format.log`
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T182500Z\antigravity-tests.log`

### Run 2026-12-19T20:04:00Z (mutation checks on clean commit 315170a)
- Revision: `315170a5a6bb5a38f505c5202e999c6d84b38266` (clean commit; detached mutation worktree removed afterwards)
- Environment: local Windows, .NET 10 Release build
- Execution:
  - Disabled the `antigravity` arm in `AgentTargets.cs` (`SP3`) and ran `TemplateTests|InstallerTests` -> 36 failed, 206 passed (`SP3_MUT_EXIT=1`)
  - Earlier mutations confirmed killed: `UsesSkillLayout: false` on `315170a` (3 failed, 239 passed), `ToolName != "{0}"` on `16f4e37` (4 failed, 58 passed), removing `"antigravity"` from `JsonAgentConfigRegistrar` on `16f4e37` (24 failed, 156 passed)
- Artifacts:
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T200400Z\mutation-disable-arm.diff`
  - `<USERPROFILE>\.gemini\antigravity-cli\brain\e296b4b4-996c-4b92-b520-5576ca2c7e98\scratch\proof\46\2026-12-19T200400Z\mutation-disable-arm.log`

## Evidence Table

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Empty base folder, `install --agent antigravity` | `.gemini/config/mcp_config.json` contains `mcpServers.contextguru` (`command: "contextguru"`, `args: []`) and four marked `SKILL.md` files exist under `.gemini/config/skills/cg-*/SKILL.md` | `Install_WritesMarkedFiles_AndRegistersServer(agent: "antigravity")` and `Install_Twice_ChangesNothing(agent: "antigravity")` passed; explicit `UsesSkillLayout: true` verified in `TemplateTests` | `2026-12-19T182500Z/antigravity-tests.log` (Run 2026-12-19T18:25:00Z) | pass |
| AC2 | Config with other servers, install then uninstall | Only `contextguru` and the four marked files are removed; other servers and keys stay | `Install_KeepsOtherConfigKeys_Order_AndLiteralCharacters_AcrossUninstall`, `Uninstall_RemovesOnlyMarkedFilesAndTheEntry`, `Install_ExistingConfig_IsBackedUp_AndNotAgainWhenUnchanged` all passed for `antigravity` | `2026-12-19T182500Z/antigravity-tests.log` (Run 2026-12-19T18:25:00Z) | pass |
| AC3 | Unparseable config on install/uninstall | Nothing is written and exit code is 1 | All 7 `Install_UnparseableConfig_ChangesNothing_AndReportsWhy` cases for `antigravity` (matching `cursor`), plus `Install_InvalidUtf8Config_ChangesNothing_AndReportsWhy`, `Install_InvalidUtf8AfterBom_ChangesNothing_AndReportsWhy`, and `Uninstall_UnparseableConfig_ChangesNothing`, all passed | `2026-12-19T182500Z/antigravity-tests.log` (Run 2026-12-19T18:25:00Z) | pass |
| AC4 | Regression for `claude|codex|cursor` and live CLI usage | Existing agents unchanged; built binary prints `claude|codex|cursor|antigravity` and exits 2 for unknown agent | Full suite 381/381 passed, build exit 0, format exit 0; `ContextGuru.exe install --agent nope` exited 2 with `Usage: contextguru install|uninstall --agent claude|codex|cursor|antigravity` | `2026-12-19T182500Z/dotnet-build.log`, `2026-12-19T182500Z/dotnet-test-full.log`, `2026-12-19T182500Z/dotnet-format.log`, `2026-12-19T180400Z/cli-usage-stderr.log`, `2026-12-19T180400Z/cli-usage-exit.log` | pass |
| Plan 2a | Live `agy` load of rendered `SKILL.md` files via `--add-dir` | `agy` discovers all four `cg-*` skills with our exact frontmatter and body | `agy` 1.6.1 listed all four `cg-*` skills from `<scratch>\agy-probe\.agents\skills\cg-*\SKILL.md` | `2026-12-19T181700Z/agy-add-dir-probe.log` (Run 2026-12-19T18:17:00Z) | pass |
| Plan 2b | Live `agy` check of global `~/.gemini/config/skills/` discovery and MCP tool list from throwaway `mcp_config.json` | `agy` lists global skills and `contextguru` tools | Not run: user approved Option A (zero changes to real `~/.gemini/config/`). `--add-dir` covers workspace `.agents/skills/` only; global path and throwaway `mcp_config.json` redirect remain unverified. | Approved gap (user selected Option A) | not run |
| Plan 5 | Hand check: save in Antigravity, read in Claude Code, and reverse | Handoff round-trips between Antigravity and Claude Code | Not run: user approved Option A to defer real-config interactive hand check as follow-up. | Approved gap (user selected Option A) | not run |
| Mutation (`SP3`) | Disable `antigravity` arm in `AgentTargets.cs` and run `TemplateTests\|InstallerTests` | Tests fail | 36 failed, 206 passed (`SP3_MUT_EXIT=1`); other 3 mutations also killed | `2026-12-19T200400Z/mutation-disable-arm.log`, `2026-12-19T200400Z/mutation-disable-arm.diff` (Run 2026-12-19T20:04:00Z) | pass |

## Verdict
Verification: Incomplete (user approved proceeding with Plan 2b and Plan 5 as documented gaps)
Passed: 6 | Failed: 0 | Not run: 2
