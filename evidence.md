# Evidence: Issue #67 (Preview agent registration changes)

### Run 20261231T045000Z
- Revision: `1af72b4d14e8c033309e3c3a31346d7abed35a0e` (captured before commit on parent `541ce5b`; `git diff` SHA-256: `315c5fa3057da9f76c6b90ceaadb39cddb378751b12390eefb7ea384dbf50cb6`)
- Environment: local Windows, .NET 10 Release build (`src/ContextGuru/bin/Release/net10.0/contextguru.exe`)
- Execution:
  - `contextguru.exe install --all --dry-run` with stub CLIs on `PATH` (each stub writes a sentinel file if executed)
  - `contextguru.exe install --all --dry-run --agent claude`
  - `dotnet test tests/ContextGuru.Tests -c Release --no-build --filter "FullyQualifiedName~Install_AllDryRun" --verbosity normal`
  - Full suite: `pwsh -File local/build.ps1` (516 passed, 0 failed, 0 skipped, 0 warnings, format check clean)
- Note: On Windows, `Environment.GetFolderPath(SpecialFolder.UserProfile)` resolves via `SHGetKnownFolderPath` and ignores `$env:USERPROFILE`. The CLI run confirmed real-binary routing, output format, backup policy, Codex warning, and that stub CLIs on `PATH` were never executed. Isolated empty-home verification for AC3 ran through `Installer.Run` with `TempDir` in `InstallerTests`.
- Artifacts:
  - `20261231T045000Z/ac1-preview-representative.log`
  - `20261231T045000Z/ac2-conflicting-agent.log`
  - `20261231T045000Z/ac3-and-unit-tests.log`

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Representative fixture with `install --all --dry-run` | Prints every detected agent, config path, 4 command paths, backup policy, Codex rewrite warning; runs no CLIs; leaves home unchanged | Exit 0, all 7 agents printed with config + 4 command paths, `.bak/.bak.1/.bak.2` policy, Codex rewrite warning, `sentinel_exists=False`, `home_unchanged=True` | `20261231T045000Z/ac1-preview-representative.log` and `20261231T045000Z/ac3-and-unit-tests.log` (Run 20261231T045000Z) | pass |
| AC2 | Conflicting `--agent` with `install --all --dry-run` | Returns usage mentioning `install --all --dry-run` and nonzero exit code | Exit 2, empty stdout, stderr printed usage including `install --all --dry-run` | `20261231T045000Z/ac2-conflicting-agent.log` and `20261231T045000Z/ac3-and-unit-tests.log` (Run 20261231T045000Z) | pass |
| AC3 | Boundary case: no matches, repeated twice | Exit 0, repeatable output (`No detected agents.`), home directory unchanged | Exit 0 twice, identical output (`No detected agents.`), zero files/directories created in isolated `TempDir` | `20261231T045000Z/ac3-and-unit-tests.log` (`Install_AllDryRun_NoMatches_LeavesHomeDirectoryUnchangedAndRepeatable`) (Run 20261231T045000Z) | pass |

Verification: Verified
Passed: 3 | Failed: 0 | Not run: 0
