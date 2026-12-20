# Verification Evidence: #49 Add Muse Code install and uninstall

### Run 2026-12-20T01:48:00Z (final)
- Revision: `33aa855846f651e73ab60ab6bf0d232c31414b01` (clean)
- Environment: local Windows, .NET 10, Muse Code 1.5.1 (1.5.1-R11278.1), isolated throwaway `XDG_CONFIG_HOME` (and `USERPROFILE`/`HOME` for skill-shadowing tests)
- Execution:
  - `dotnet build ContextGuru.slnx -c Release --no-restore` (0 errors, 4 pre-existing `NU1903` warnings on `System.Text.Json` 11.0.0)
  - `dotnet test tests/ContextGuru.Tests -c Release --no-build --filter "Category=MuseCli" -v normal` (6/6 passed)
  - `dotnet test ContextGuru.slnx -c Release --no-build --filter "Category!=OpenCodeCli"` (487/487 passed, 0 skipped)
  - `dotnet format ContextGuru.slnx --verify-no-changes --no-restore` (exit 0)
  - `node floor-guard.mjs --base origin/main --head 33aa855846f651e73ab60ab6bf0d232c31414b01` (clean, exit 0)
  - Unregister mutation check (`Unregister` CLI call removed in detached worktree at `dadc840`): failed as expected (exit 1)
- Artifacts:
  - `2026-12-20T010800Z/muse-cli-probe.log`
  - `2026-12-20T013100Z/unregister-mutation.log`
  - `2026-12-20T014800Z/muse-cli-tests.log`
  - `2026-12-20T014800Z/full-test-suite.log`

## Evidence Table

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Install with `muse` on PATH and no settings | `mcpServers.contextguru` registered as stdio and four marked skill files exist | `MuseCli_Install_RegistersServer_IsIdempotent_AndDropsBackup` passed; settings JSON has `type: "stdio"`, `command: "contextguru"`, and 4 marked skills in `.config/muse/skills` | `2026-12-20T014800Z/muse-cli-tests.log` (Run 2026-12-20T01:48:00Z) | pass |
| AC2 | Install without `muse` on PATH | Exits 1 with message to install Muse and writes nothing | `Muse_Install_MissingCli_ThrowsAndWritesNothing` verified `InstallerException` with exact message and empty base dir (`Installer.Run` maps `InstallerException` to exit code 1 at `src/ContextGuru/Install/Installer.cs:37-40`) | `2026-12-20T014800Z/full-test-suite.log` (Run 2026-12-20T01:48:00Z) | pass |
| AC3 | Install when `contextguru` is already registered correctly | Settings bytes unchanged and no backup remains | `Muse_Install_WhenAlreadyMatches_LeavesBytesUnchanged_AndCreatesNoBackup` and `MuseCli_Install_RegistersServer_IsIdempotent_AndDropsBackup` passed | `2026-12-20T014800Z/muse-cli-tests.log`, `2026-12-20T014800Z/full-test-suite.log` (Run 2026-12-20T01:48:00Z) | pass |
| AC4 | Install then uninstall with other servers in settings | Other servers untouched | `MuseCli_InstallThenUninstall_PreservesOtherServers_AndHandlesMissingServer` passed | `2026-12-20T014800Z/muse-cli-tests.log` (Run 2026-12-20T01:48:00Z) | pass |
| AC5 | Existing `claude`, `codex`, `cursor`, `antigravity`, `opencode`, `grok` behavior | Unchanged | Full test suite passed (487 passed, 0 failed, 0 skipped, excluding `OpenCodeCli`) | `2026-12-20T014800Z/full-test-suite.log` (Run 2026-12-20T01:48:00Z) | pass |
| Edge: replace & staging | Existing entry differs (args/env/cwd/tools/required/http); remove or add fails; concurrent edit; symlinks | Staged in throwaway `XDG_CONFIG_HOME` derived from `target.ConfigPath`; failures/concurrent edits leave real file untouched; ACLs preserved | All unit tests and `MuseCli_Install_WhenDifferentArgs_ReplacesEntry` passed | `2026-12-20T014800Z/muse-cli-tests.log`, `2026-12-20T014800Z/full-test-suite.log` (Run 2026-12-20T01:48:00Z) | pass |
| Edge: malformed & strict probe | Malformed JSON, other-server `not_found`, unknown transport, explicit JSON `null` / malformed HTTP/stdio fields | Fails cleanly without modifying file | All strict-probe unit tests (including explicit `null` cases) and `MuseCli_Install_MalformedConfig_FailsAndLeavesFileUntouched` passed | `2026-12-20T014800Z/muse-cli-tests.log`, `2026-12-20T014800Z/full-test-suite.log` (Run 2026-12-20T01:48:00Z) | pass |
| Edge: duplicate skills | Native `$CONFIG_DIR/skills` with isolated competing `~/.agents/skills/cg-*` and `~/.codex/skills/cg-*` in both install orders | Native copy selected; uninstall leaves both shared copies intact | `MuseCli_NativeSkill_ShadowsIsolatedSharedCopy_AndUninstallLeavesSharedCopy` (`sharedFirst: true` and `false`) passed | `2026-12-20T014800Z/muse-cli-tests.log`, `2026-12-20T010800Z/muse-cli-probe.log` (Run 2026-12-20T01:48:00Z) | pass |
| Edge: unregister mutation | Break `Unregister` CLI call | Uninstall tests fail | Detached worktree mutation at `dadc840` failed as expected (exit 1) | `2026-12-20T013100Z/unregister-mutation.log` (Run 2026-12-20T01:48:00Z) | pass |
| Manual-1 | Run all 4 commands by hand with an argument in interactive Muse session | Tools invoked cleanly in live session | Not run (requires interactive Muse session and modifying live user config; approved as deferred gap by user) | Approved Option A (deferred gap) | not run |

Verification: Incomplete
Passed: 9 | Failed: 0 | Not run: 1
`Manual-1` is approved as a deferred gap (Option A).
