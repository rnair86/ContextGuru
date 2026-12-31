# Evidence: Issue #69 (Verify an agent registration locally)

### Run 20261231T070300Z
- Revision: `221adaab7bc27198d7504ad9247336b6c67b447d` (clean commit on `feat/69-verify-agent-registration` above `origin/main` `77967a1`)
- Environment: local Windows, .NET 10 Release build (`src/ContextGuru/bin/Release/net10.0/contextguru.exe`)
- Execution:
  - `contextguru.exe doctor --agent vim` (safe live CLI check on `221adaa`)
  - `dotnet test tests/ContextGuru.Tests -c Release --no-build --filter "FullyQualifiedName~Doctor_Agent_" --verbosity normal` (14 passed, 0 failed; includes real MCP `tools/list` probe via temp DB, OpenCode `mcp.servers` + `opencode.jsonc`, 250 KB noisy stderr, bare CWD command guard, locked command file, duplicate `id`, wrong tool names)
  - Full suite: `pwsh -File local/build.ps1` (541 passed, 0 failed, 0 skipped, 0 warnings, format check clean)
- Note: On Windows, `Environment.GetFolderPath(SpecialFolder.UserProfile)` resolves via `SHGetKnownFolderPath` and ignores `$env:USERPROFILE` overrides, so isolated fixture checks ran through `Doctor.RunAgent` with `TempDir` and null/temp probe database.
- Artifacts:
  - `20261231T070300Z/cli-invalid-agent.log`
  - `20261231T070300Z/doctor-agent-tests.log`

| Criterion | Scenario | Expected | Observed | Evidence | Status |
|---|---|---|---|---|---|
| AC1 | Valid fixture (`claude` and `opencode` installed, real `contextguru` server probed via production null temp DB) | Reports 4/4 marked commands, `probe: verified`, and 4 expected tools; exits 0 | Exit 0, empty stderr, reported `commands: 4/4 present and marked`, `probe: verified (4 tools: save_context, get_context, list_contexts, remove_context)` for both `claude` and `opencode`; `opencode.jsonc` rejected with exit 1 | `20261231T070300Z/doctor-agent-tests.log` (Run 20261231T070300Z) | pass |
| AC2 | Missing or locked command (`cg-get-context.md` deleted; `cg-save-context.md` locked), duplicate `id`, wrong tool names | Names affected file or reports failure, exits nonzero, leaves config untouched | Exit 1 for missing command, locked command, duplicate `id`, and wrong tool names (`a,b,c,d`); noisy 250 KB stderr verified without deadlocking | `20261231T070300Z/doctor-agent-tests.log` (Run 20261231T070300Z) | pass |
| AC3 | Boundary case: unavailable probe executable (repeated), bare command not on `searchPath` with planted CWD file, and `grok` | Reports `probe: unverified` without rewriting config or executing CWD binary; repeatable | Exit 0 with `probe: unverified`, config bytes and timestamps unchanged, planted CWD file never executed, `grok` reported `probe: unverified` | `20261231T070300Z/doctor-agent-tests.log` (Run 20261231T070300Z) | pass |
| CLI | Invalid agent (`contextguru.exe doctor --agent vim`) | Usage mentioning `doctor --agent` and exit 2 | Exit 2, empty stdout, stderr printed usage including `doctor --agent` | `20261231T070300Z/cli-invalid-agent.log` (Run 20261231T070300Z) | pass |

Verification: Verified
Passed: 4 | Failed: 0 | Not run: 0
