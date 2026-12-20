# Proof Evidence: #48 Add Grok Build install and uninstall

## Verification Context

### Run 2026-12-20T00:25:00Z
- Revision: `de1aabde1e08c7d8ccc5bf8b55dde08c1de7e86c` (clean)
- Environment: Windows, .NET 10, Release build, Grok Build CLI `1.0.112 (87734434fd21)` at `%USERPROFILE%\.grok\bin\grok.exe`
- Execution:
  - `dotnet build ContextGuru.slnx -c Release --no-restore` (0 errors, 4 pre-existing `NU1903` warnings)
  - `dotnet test tests/ContextGuru.Tests -c Release --no-build --filter "Category=GrokCli"` (4 passed, 0 failed)
  - `dotnet test ContextGuru.slnx -c Release --no-build --filter "Category!=OpenCodeCli"` (441 passed, 0 failed, 0 skipped)
  - `dotnet format ContextGuru.slnx --verify-no-changes --no-restore` (exit 0)
- Artifacts:
  - `2026-12-20T002500Z/grok-cli-tests.log`
  - `2026-12-20T002500Z/full-test-suite.log`
  - `2026-12-19T235800Z/grok-cli-probe.log`
  - `2026-12-19T235800Z/grok-inspect-coexistence.log`

## Evidence Table

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Install with `grok` on PATH and no config | Server registered in `config.toml` and 4 marked skill files exist under `.grok/skills` | `GrokCli_Install_RegistersServer_IsIdempotent_AndDropsBackup` passed; probe wrote `[mcp_servers.contextguru]` and `grok mcp list` listed it | `2026-12-20T002500Z/grok-cli-tests.log`, `2026-12-19T235800Z/grok-cli-probe.log` (Run 2026-12-20T00:25:00Z) | pass |
| AC2 | Install without `grok` on PATH | Exits 1 with message to install Grok and add its `bin` folder to PATH, writes nothing | `Grok_Install_MissingCli_ThrowsWithBinHint_AndWritesNothing` passed | `2026-12-20T002500Z/full-test-suite.log` (Run 2026-12-20T00:25:00Z) | pass |
| AC3 | Re-run install when server already registered | Config bytes unchanged and no backup remains | `GrokCli_Install_RegistersServer_IsIdempotent_AndDropsBackup` and `Grok_Install_UnchangedConfig_DropsBackup` passed | `2026-12-20T002500Z/grok-cli-tests.log` (Run 2026-12-20T00:25:00Z) | pass |
| AC4 | Uninstall with no config file | Succeeds without CLI and removes only marked skills | `Grok_Uninstall_WithoutConfig_SucceedsWithoutCli_AndRemovesOnlyMarkedSkills` and `Grok_CliRunner_UninstallWithoutConfig_ExitsZero` passed | `2026-12-20T002500Z/full-test-suite.log` (Run 2026-12-20T00:25:00Z) | pass |
| AC5 | Claude Code already registers `contextguru`; install then uninstall Grok | No duplicate/conflict in `grok inspect` / `grok mcp list` and Claude's `.claude.json` is untouched | `grok inspect` showed `contextguru (stdio) ~/.claude.json [claude]` before add and `contextguru (stdio) config` after add (still 4 MCP servers, no duplicate); `GrokCli_CoexistenceWithClaude_LeavesClaudeConfigUntouched` verified `grok mcp list` before/after install/uninstall and `.claude.json` byte-identical | `2026-12-19T235800Z/grok-inspect-coexistence.log`, `2026-12-20T002500Z/grok-cli-tests.log` (Run 2026-12-20T00:25:00Z) | pass |
| AC6 | Regression for `claude`, `codex`, `cursor` (plus `antigravity`, `opencode`) | Existing behavior unchanged | Full test suite passed: 441 passed, 0 failed, 0 skipped (`OpenCodeCli` excluded) | `2026-12-20T002500Z/full-test-suite.log` (Run 2026-12-20T00:25:00Z) | pass |
| Extra | Backup retention, full unrelated server block, protected Windows ACL, and CLI timeout/overflow | Original bytes retained, full `[mcp_servers.other]` block preserved, protected DACL copied to backup, timeout/overflow fail fast | `GrokCli_InstallThenUninstall_PreservesOtherServers_RetainsBackups_AndHandlesMissingServer`, `Grok_Install_PreservesProtectedWindowsAclOnBackup`, and `AgentCliTests` (3/3) passed | `2026-12-20T002500Z/grok-cli-tests.log`, `2026-12-20T002500Z/full-test-suite.log` (Run 2026-12-20T00:25:00Z) | pass |
| Extra | `grok mcp list-tools contextguru` | Lists 4 ContextGuru tools | Returned `get_context`, `list_contexts`, `remove_context`, `save_context` | `2026-12-19T235800Z/grok-inspect-coexistence.log` (Run 2026-12-19T23:58:00Z) | pass |
| Extra | Malformed `config.toml` on install | Fails and leaves file untouched, no backup | `GrokCli_Install_MalformedConfig_FailsAndLeavesFileUntouched` passed | `2026-12-20T002500Z/grok-cli-tests.log` (Run 2026-12-20T00:25:00Z) | pass |
| Manual-1 | Duplicate skill check vs shared `~/.agents/skills/cg-*` in both install orders | Record which copy Grok selects, tool invocation, and uninstall result | Requires modifying real `~/.agents/skills` and `~/.grok/skills` and interactive Grok session | Approved gap (user selected Option A) | not run |
| Manual-2 | Manual hand check of 4 `cg-*` commands in Grok with cross-agent readback | Save in Grok, read from Claude/Codex/Cursor and reverse | Requires interactive Grok session and real agent config | Approved gap (user selected Option A) | not run |

## Verification Verdict
Verification: Incomplete (Manual-1 and Manual-2 approved as deferred gaps by user)
Passed: 9 | Failed: 0 | Not run: 2
