# Proof Evidence: Issue #47 - Add OpenCode install and uninstall

### Run 2026-12-19T23:22:00Z
- Revision: `aaaa23b4f56b913c234b61707851a2bff607729b` (clean)
- Environment: local Windows 11, .NET 10.0, OpenCode CLI v2.6.4 (redirected via `XDG_CONFIG_HOME`, `XDG_DATA_HOME`, `XDG_CACHE_HOME`, `XDG_STATE_HOME` to throwaway temp folders)
- Execution:
  - `dotnet format ContextGuru.slnx --verify-no-changes --no-restore` (exit 0)
  - `dotnet build ContextGuru.slnx -c Release --no-restore` (exit 0, 0 errors)
  - `dotnet test tests/ContextGuru.Tests -c Release --no-build --filter "Category=OpenCodeCli"` (exit 0, 4 passed, 0 failed)
  - `dotnet test ContextGuru.slnx -c Release --no-build` (exit 0, 423 passed, 0 failed, 0 skipped)
  - Real `~/.config/opencode` contents unchanged (no `opencode.json` or `opencode.jsonc` created)
- Artifacts:
  - `2026-12-19T232200Z/opencode-cli-tests.log`
  - `2026-12-19T232200Z/full-test-suite.log`
  - `2026-12-19T225800Z/real-opencode-dir.log`

## Evidence Table

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Real OpenCode install with no config | `opencode.json` has `mcp.servers.contextguru` (`type: "local"`, `command: ["contextguru"]`) and 4 marked command files exist | Passed (4/4 `OpenCodeCli` tests) | `2026-12-19T232200Z/opencode-cli-tests.log` | pass |
| AC2 | Existing config with other servers and top-level keys | Install then uninstall removes only `contextguru` and marked files | Passed (including deep-equality check on remaining server) | `2026-12-19T232200Z/full-test-suite.log` | pass |
| AC3 | `opencode` missing from PATH and entry absent | Exits 1 with message to install OpenCode and writes nothing | Passed | `2026-12-19T232200Z/full-test-suite.log` | pass |
| AC4 | Unparseable config, JSONC comments, or `opencode.jsonc` | Exits 1, does not invoke CLI, changes nothing | Passed (including both-files-exist case) | `2026-12-19T232200Z/full-test-suite.log` | pass |
| AC5 | Regression for `claude`, `codex`, `cursor`, `antigravity` | All existing tests pass unchanged | Passed: 423 passed, 0 failed, 0 skipped; real `~/.config/opencode` untouched | `2026-12-19T232200Z/full-test-suite.log`, `2026-12-19T225800Z/real-opencode-dir.log` | pass |

Verification: Verified
Passed: 5 | Failed: 0 | Not run: 0
