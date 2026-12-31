# Verification evidence for #66

### Run 2026-12-31T03:54:02Z
- Revision: `390728158efe06fb0fd45529c0a36d0006482b8d` (clean tree)
- Environment: local Windows, pwsh 7.4+, .NET 10 SDK (global.json)
- Execution: `pwsh -File local/build.ps1`; targeted `dotnet test ... --filter "FullyQualifiedName~InstallerTests.Agents_List|FullyQualifiedName~InstallerTests.Run_MissingUnknownOrExtraArguments|FullyQualifiedName~InstallerTests.Process_OtherArguments" --logger "console;verbosity=detailed"`; `dotnet src/ContextGuru/bin/Release/net10.0/ContextGuru.dll agents`
- Artifacts: `2026-12-31T035402Z/build.log`, `2026-12-31T035402Z/agents-tests.log`, `2026-12-31T035402Z/cli-usage.log`, `2026-12-31T035402Z/revision.txt`

### Run 2026-12-31T04:00:56Z
- Revision: `3471480ebb9044499812c075a93a40070ca6a671` (clean tree)
- Environment: local Windows, pwsh 7.4+, .NET 10 SDK (global.json)
- Execution: `pwsh -File local/build.ps1`; targeted `dotnet test ... --filter "FullyQualifiedName~InstallerTests.Agents_List|FullyQualifiedName~InstallerTests.Process_AgentsBadArguments|FullyQualifiedName~InstallerTests.Run_MissingUnknownOrExtraArguments|FullyQualifiedName~InstallerTests.Process_OtherArguments" --logger "console;verbosity=detailed"`; `dotnet src/ContextGuru/bin/Release/net10.0/ContextGuru.dll agents`
- Artifacts: `2026-12-31T040056Z/build.log`, `2026-12-31T040056Z/agents-tests.log`, `2026-12-31T040056Z/cli-usage.log`, `2026-12-31T040056Z/revision.txt`

### Run 2026-12-31T04:15:27Z
- Revision: `90a684752a68288afd24df501f4ea7841d6e15f2` (clean tree)
- Environment: local Windows, pwsh 7.4+, .NET 10 SDK (global.json)
- Execution: `pwsh -File local/build.ps1`; targeted `dotnet test ... --filter "FullyQualifiedName~InstallerTests.Agents_List|FullyQualifiedName~InstallerTests.Process_AgentsBadArguments|FullyQualifiedName~InstallerTests.Run_MissingUnknownOrExtraArguments|FullyQualifiedName~InstallerTests.Process_OtherArguments" --logger "console;verbosity=detailed"`; `dotnet src/ContextGuru/bin/Release/net10.0/ContextGuru.dll agents`; `dotnet src/ContextGuru/bin/Release/net10.0/ContextGuru.dll agents --list` (user path redacted)
- Artifacts: `2026-12-31T041527Z/build.log`, `2026-12-31T041527Z/agents-tests.log`, `2026-12-31T041527Z/cli-usage.log`, `2026-12-31T041527Z/cli-list.log`, `2026-12-31T041527Z/revision.txt`

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Representative fixture with configs for all seven agents and CLI stubs for codex/opencode/grok/muse | Each supported agent reported once with its evidence | Test passed: 7 lines, one per agent (claude/cursor/antigravity `config`, others `cli`) | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| AC1 | Claude Code CLI `claude` on PATH with readable config | Reports `claude: cli <path>` once | Test passed: `claude: cli <path>` | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| AC1 | Antigravity CLI `agy` on PATH with readable config | Reports `antigravity: cli <path>` once | Test passed: `antigravity: cli <path>` | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| AC1 real CLI | Compiled `agents --list` on this machine | Reports claude and antigravity with CLI evidence | Exit 0; `claude: cli <USER>\.local\bin\claude.exe`, `antigravity: cli <USER>\AppData\Local\agy\bin\agy.exe` plus other agents | 2026-12-31T041527Z/cli-list.log (Run 2026-12-31T04:15:27Z) | pass |
| AC1 edge | CLI-backed agent without CLI on PATH but readable config | Reports `config <path>` evidence | Test passed: `codex: config <path>` | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| AC2 | Config file exists but is locked/unreadable | Reports `unknown <path>: <reason>`, exit 0 | Test passed: one `claude: unknown <path>: ...` line, exit 0 | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| AC2 | Config path is a directory | Reports `unknown <path>: path is a directory.`, exit 0 | Test passed: exact expected line | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| AC2 | CLI file exists but is locked/unreadable | Reports `unknown <path>: <reason>`, exit 0 | Test passed: one `codex: unknown <path>: ...` line, exit 0 | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| AC2 | Unreadable CLI with readable config (SP1) | Reports `unknown` for the CLI path, no config fallback | Test failed before fix with config fallback; passed after fix with unknown CLI path | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| AC3 | Empty base folder and empty search path, run twice | No output, exit 0, no filesystem changes, repeatable | Test passed twice: `(0, "", "")`, directory entries unchanged | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| Invalid args | Bad `agents` argument forms (`agents`, `agents list`, extra args) | Usage on stderr, exit 2, no output/state | Unit theory and process tests passed; compiled CLI `agents` exited 2 with usage naming `agents --list` | 2026-12-31T041527Z/agents-tests.log, 2026-12-31T041527Z/cli-usage.log (Run 2026-12-31T04:15:27Z) | pass |
| Process routing | `Program.cs` routes `agents` to `Installer.Run` | Installer usage on stderr, not generic host usage | Process test passed asserting `Usage: contextguru install|uninstall --agent` prefix | 2026-12-31T041527Z/agents-tests.log (Run 2026-12-31T04:15:27Z) | pass |
| Full build | `pwsh -File local/build.ps1` | Restore, build, all tests, format check pass | Build succeeded, 508 passed / 0 failed, format check passed | 2026-12-31T041527Z/build.log (Run 2026-12-31T04:15:27Z) | pass |

Verdict: Verified (13 pass, 0 fail, 0 not run).
