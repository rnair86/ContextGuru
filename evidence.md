# Evidence: Issue #68 (Register all detected agents in one command)

### Run 20261231T061300Z
- Revision: `07583fc0f8ddbad5e6000a61fa50b6e16006bb20` (clean commit on `feat/68-install-all-agents` above `origin/main` `2b32413`)
- Environment: local Windows, .NET 10 Release build (`src/ContextGuru/bin/Release/net10.0/contextguru.exe`)
- Execution:
  - `contextguru.exe install --all --agent claude` (safe live CLI check from Run 20261231T060700Z; argument handling unchanged)
  - `dotnet test tests/ContextGuru.Tests -c Release --no-build --filter "FullyQualifiedName~Install_All_" --verbosity normal` (12 passed, 0 failed)
  - Full suite: `pwsh -File local/build.ps1` (527 passed, 0 failed, 0 skipped, 0 warnings, format check clean)
- Note: On Windows, `Environment.GetFolderPath(SpecialFolder.UserProfile)` resolves via `SHGetKnownFolderPath` and ignores `$env:USERPROFILE` overrides, so mutating `install --all` was NOT run against the real user profile. AC1, AC2, AC3, lone surrogate key/value/entry handling, and `searchPath` forwarding are verified against isolated `TempDir` fixtures via `Installer.Run` in `InstallerTests.cs`.
- Artifacts:
  - `20261231T060700Z/cli-conflicting-agent.log`
  - `20261231T061300Z/install-all-tests.log`

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Representative fixture (`claude`, `cursor`, `antigravity` detected) | Each detected agent receives 4 managed commands, 1 `contextguru` registration, preserved `other` server, and `.bak` backup; undetected agents untouched | Exit 0, empty stderr, all 3 detected agents got 4 managed commands + 1 `contextguru` entry + preserved `other` + `.bak`; undetected agents untouched | `20261231T061300Z/install-all-tests.log` (Run 20261231T061300Z) | pass |
| AC2 | Failed target (`cursor` ReadOnly; `claude` lone surrogate in JSON key `{"\ud800": 1}` and value `{"x": "\ud800"}`; bad `contextguru.command` surrogate replaced) | Failed target named on stderr, remaining targets still attempted, nonzero exit code, bad file untouched; undecodable `contextguru` entry replaced cleanly with backup | Exit 1 for ReadOnly and root key/value surrogates (remaining targets installed, bad file untouched); exit 0 for bad `contextguru.command` surrogate (replaced with valid entry, `.bak` preserved) | `20261231T061300Z/install-all-tests.log` (Run 20261231T061300Z) | pass |
| AC3 | Boundary case: repeated `install --all`, plus no matches, unknown evidence, and CLI stub `searchPath` | Second run creates no duplicate registrations or extra backups; no matches and unknown evidence exit 0; CLI stub in `searchPath` is invoked | Repeat run exited 0 with 1 `contextguru` entry, unchanged `.bak` list, and untouched timestamps; empty home and unknown evidence exited 0 with `No detected agents.`; `grok` stub in `searchPath` was invoked | `20261231T061300Z/install-all-tests.log` (Run 20261231T061300Z) | pass |
| CLI | Conflicting `--agent` (`contextguru.exe install --all --agent claude`) | Usage mentioning `install --all [--dry-run]` and nonzero exit code | Exit 2, empty stdout, stderr printed usage including `install --all [--dry-run]` | `20261231T060700Z/cli-conflicting-agent.log` (Run 20261231T060700Z) | pass |

Verification: Verified
Passed: 4 | Failed: 0 | Not run: 0
