# AGENTS.md

> Guidance for AI coding agents working in this repo. Read this first.
> **Before building, changing, or debugging anything: verify live state** (read the actual
> code, schema, config, and deployed branch). Do not act on stale assumptions.

<!-- agents-md:begin id=communication -->
## Talking to the human

How to format replies. The reader works in a terminal and finds dense walls of text hard to parse.

- Lead with the answer in one sentence. Put the detail after it.
- Short paragraphs, 2 to 3 sentences max, with a blank line between them.
- Bold at most one thing per message. If everything is bold, nothing stands out.
- Three or more items become a list, not a packed paragraph.
- No em-dashes. Use a period or a comma.
- No emojis in replies unless the human asks for them.
- Plain language over jargon. Explain as if the reader is smart but not deep in this stack.
- Keep replies short. If a reply would run long, give the headline and ask before expanding.
- End with at most one question.
<!-- agents-md:end id=communication -->

<!-- agents-md:begin id=overview -->
## Overview
ContextGuru is a local MCP server (C#, .NET 10, stdio) that stores short coding-agent handoffs in a shared SQLite file, so work saved in Claude Code, Codex, Cursor, Antigravity, OpenCode, Grok Build or Muse Code can be read back in any of them. Four tools (save, get, list, remove) are called by four commands: `/cg-save-context [name]`, `/cg-get-context [name]`, `/cg-list-contexts`, `/cg-remove-context {name}` (`$cg-*` skills in Codex). It ships as a `dotnet tool` built locally.

Status: v1 implemented and accepted on Windows (Tasks 0 to 15 complete). The source of truth is `docs/designs/contextguru.md` (Status: Implemented). Spike notes, acceptance results and the task plan are kept in the gitignored `private/` folder.
<!-- agents-md:end id=overview -->

<!-- agents-md:begin id=commands -->
## Commands
All commands below are live on Windows (PowerShell 7.4+ for `local/` scripts):

- Restore: `dotnet restore`
- Build: `dotnet build ContextGuru.slnx -c Release`
- Test: `dotnet test ContextGuru.slnx -c Release --no-build`
- One test class: `dotnet test tests/ContextGuru.Tests -c Release --filter "FullyQualifiedName~<ClassName>"`
- Lint / format check: `dotnet format ContextGuru.slnx --verify-no-changes`
- Local build (restore, build, test, format): `pwsh -File local/build.ps1`
- Local pack and global tool install: `pwsh -File local/install.ps1`
- Run MCP server / diagnostics: `contextguru`, `contextguru --doctor`
- Detect installed agents: `contextguru agents --list`
- Register / unregister an agent: `contextguru install --agent claude|codex|cursor|antigravity|opencode|grok|muse`, `contextguru uninstall --agent <same list>`

The spike confirmed the plain `dotnet test` forms above. `dotnet test --solution` and `--project` fail here.
<!-- agents-md:end id=commands -->

<!-- agents-md:begin id=testing -->
## Testing
xUnit v2 (`xunit` 2.9.3) in `tests/ContextGuru.Tests` (325 tests). `TempDir` gives each test a throwaway folder. xUnit v2 has no dynamic skip, so a test that cannot set up (for example no link can be made) must fail, not return. Store tests use a temporary SQLite file and a settable `FixedTimeProvider`. Host and tool tests (`ServerHostTests`, `StdioToolTests`) start the built tool through `ServerProcess` and `ServerSession` with timeouts on every wait. Installer tests (`InstallerTests`, `TemplateTests`) use a temporary base folder and set `CODEX_HOME` when invoking `codex`. All tests run on Windows. Linux and macOS are not tested in v1. Build, tests and format check must pass before a change is done. Warnings are errors.
<!-- agents-md:end id=testing -->

<!-- agents-md:begin id=structure -->
## Project structure
- `docs/designs/contextguru.md`: the design and 34-item implementation plan (phases 0 to 5)
- `private/`: gitignored local notes (spike, acceptance, plan, reviews), not published
- `src/ContextGuru.Core`: class library with zero NuGet packages (`Models/`, `Template/HandoffTemplate.cs`, `Projects/` with `ProjectKey`, `IProjectResolver` and `IGitRevisionReader`, `Storage/` seams `IContextStore`/`IStartupMigration`/`IDatabaseDiagnostics`, `Operations/` deep modules `ContextOperations` and `DiagnosticsRunner`, `Install/` pure targets, contracts, template renderer and embedded command templates)
- `src/ContextGuru.Infrastructure`: class library referencing `ContextGuru.Core` and `Microsoft.Data.Sqlite` (`BoundedProcess.cs`; `Storage/` SQLite store, migrations, startup migration and diagnostics; `Projects/FileSystemProjectResolver.cs` and `Projects/HandoffGit.cs`; `Install/` atomic file writer, JSON registrar (claude, cursor, antigravity), CLI registrars (Codex, OpenCode, Grok, Muse), `StrictJsonConfig`, `AgentCli` shared CLI helpers, `AgentInstaller`)
- `src/ContextGuru`: thin console host packaged as a `dotnet tool` (`Program.cs`, `Doctor.cs`, `Tools/` thin MCP adapter and wire records, `Install/Installer.cs` CLI runner)
- `tests/ContextGuru.Tests`: xUnit tests plus `TempDir`, `FixedTimeProvider` and `ServerProcess`/`ServerSession` helpers
- `local/`: `build.ps1` and `install.ps1` (Windows)
- `README.md`: short user guide
<!-- agents-md:end id=structure -->

<!-- agents-md:begin id=conventions -->
## Code style & conventions

- C# on `net10.0`, nullable enabled, implicit usings, file-scoped namespaces. `.editorconfig` plus `dotnet format` enforce style.
- `AnalysisLevel` is `latest-recommended` and `TreatWarningsAsErrors` is on.
- Central package versions in `Directory.Packages.props`.
- Keep it simple and incremental. Do not overengineer or program defensively. Use the latest APIs and SDKs.
- Core has no MCP and no logging packages. The store is synchronous (`IContextStore`).
- Tool wire format: snake_case via `[JsonPropertyName]`, nulls sent as `null`, errors as `isError: true` with one text message.
- Return errors as `new CallToolResult { IsError = true, Content = [new TextContentBlock { Text = "..." }] }`. A thrown exception has its message rewritten by the SDK, so the exact error text would be lost.
- Pin package versions in `Directory.Packages.props` (`ModelContextProtocol` 2.4.0, `Microsoft.Data.Sqlite` 11.0.0, `Serilog.Sinks.File` 7.0.0).
- Never log handoff content. In server mode nothing but the protocol may reach stdout.
- Keep README short.
<!-- agents-md:end id=conventions -->

<!-- agents-md:begin id=git -->
## Git & PR workflow
Default branch is `main`. Work for each task goes on a branch named `task-<N>-<short-name>` (for example `task-0-spike`) and ships by pull request. The PR body says `Closes #<issue>`. Commit messages are short sentences, for example "Record spike results". No PR template exists.
<!-- agents-md:end id=git -->

<!-- agents-md:begin id=gotchas -->
## Gotchas & hard-won lessons
Confirmed by the spike (notes in `private/spike.md`, not in the repo):

- `BeginTransaction()` takes the write lock at BEGIN. The wait on a held lock is roughly the larger of `Default Timeout` and `busy_timeout`, not the smaller. Both are set to 5 s and a test must still prove the write lock.
- A fresh SQLite connection has `busy_timeout` 0, so set the pragma on every connection.
- Only Claude Code supports MCP roots. Codex and Cursor start the server in the project folder, so `projectPath` and the working folder cover them. MCP roots support is unverified for Antigravity, OpenCode, Grok and Muse, so they rely on the same fallback.
- Codex commands are skills (`.agents/skills/<name>/SKILL.md`, run as `$<name>`), not `/name` prompts. Cursor and Claude Code use `/name` command files. Codex and Cursor have no argument placeholder, so a command body must say exactly what to pass to the tool.
- `AgentInstaller` picks the registrar by agent name (`IAgentConfigRegistrar.Agents`), and a name claimed by two registrars throws. CLI-driven registrars (Codex, OpenCode, Grok, Muse) share `AgentCli` for finding and running the agent CLI with a bounded deadline and output cap. Antigravity uses the JSON registrar (`~/.gemini/config/mcp_config.json`).
- OpenCode v2 has no `mcp remove`, accepts `//` comments in `opencode.json` and rewrites a malformed file while exiting 0, so install and uninstall refuse `opencode.jsonc` and parse `opencode.json` strictly. `muse mcp get` rejects `--user`. Grok may not be on PATH (the installer does not guess `~/.grok/bin`), so the CLI must be found by `AgentCli.Find`.
- Codex MCP config is TOML (`~/.codex/config.toml`). No TOML package is needed: the installer runs `codex mcp add` and `codex mcp remove` with `CODEX_HOME` set to the target config folder (Task 13). Never run codex in tests without it.

Learned while building Tasks 2 and 3:

- `.editorconfig` sets `end_of_line = crlf`. `sed -i` or a file copy can flip a file to LF and `dotnet format --verify-no-changes` then fails with ENDOFLINE. Run `dotnet format ContextGuru.slnx` to fix it.
- Edit C# with the editor tool, not a script. Python heredocs and shell quoting mangle backslash escapes such as `\n` inside string literals.
- A test that must exercise a link can use a junction on Windows (`mklink /J`), which needs no privilege. Check such a test by disabling the feature and confirming the test fails.

Learned while building Tasks 4 to 6:

- Connections use `Pooling=False`, `Default Timeout=5` and `busy_timeout=5000`. A busy read cannot be provoked with a plain write lock in WAL. The store test uses a second connection in EXCLUSIVE locking mode.
- The host is built without default configuration sources, so project `appsettings.json` and logging environment variables cannot change it or make the SDK log request payloads. Serilog has no file size cap.
- A failed or newer-schema migration does not stop the server. It is logged and `StartupMigration.Completion` is faulted, so tools must await `Completion` and report the fault. If the database folder cannot be created, the store is not registered, so tools must handle that too.
- A mutation check needs a test that really can fail. The `contexts_latest` index already orders ties by id, so the tie-break test drops the index first.

Carried over from the design:

- WAL needs a local disk. Network or synced folders can corrupt the database.
- Several agent processes share one database file, so every write is a short `BEGIN IMMEDIATE` transaction. Codes 5 and 6 map to `DatabaseBusyException`.
- Stored handoff text is untrusted. `get_context` wraps the body in `<<<HANDOFF {id} BEGIN/END>>>` with a random id and returns `agent_instructions`.
- Project identity uses the `projectPath` argument, then MCP roots, then the server working folder. The `.git` walk is done by hand without calling `git`. Saving a handoff does run bounded read-only `git` calls via `HandoffGit` to record the commit, optional branch, and changed paths.
<!-- agents-md:end id=gotchas -->

<!-- agents-md:begin id=security -->
## Security & secrets
No `.env` files. The only environment variable is `CONTEXTGURU_DB`, which overrides the database path. The database is plaintext and holds handoffs, so never put secrets in a handoff or in test data. On Linux and macOS the data folder is mode 0700 and the file 0600.
<!-- agents-md:end id=security -->

<!-- agents-md:begin id=boundaries -->
## Boundaries
The most important section. Keep it current.

- ✅ **Always**: read `docs/designs/contextguru.md` before implementing. Work in small steps and validate each one. Write tests in the same phase as the code. Follow the phase order and each phase's "Done when" check.
- ⚠️ **Ask first**: installing any package (each NuGet package needs approval, including Serilog packages and any TOML package). Deleting files. Changing the design, size caps, tool names or schema. Reversing a decision already made in the design. Adding GitHub Actions or publishing (deferred to v2).
- 🚫 **Never**: run destructive git commands (`reset --hard`, `push --force`). Commit secrets or real database files. Write anything but protocol to stdout in server mode. Log handoff content. Touch real agent configuration in tests (the installer takes a base folder).
<!-- agents-md:end id=boundaries -->

## Notes
<!-- Human-owned. Anything you write here is never touched by re-runs of agents-md. -->
## Working Instructions
- Work on 1 issue at a time
- Use the Github tools to read the Issue that are created in Github in Todo status  not from the spec/plan document 
- When starting work on an issue move its status in github from `Todo` to `In Progress`
- When Implementiing the Task, Use superpowers:subagent-driven-development skill to spin up a subagent to do the implementation.
- Develop the feature, Do not skip any step from the 5 step red-green-refactor cycle 
- Thoroughly test the feature with unit tests and integration tests and fix any issues
- Check off the completed tasks in the Plan document once the task is completed and tested
- Once the task is completed and properly tested by the subagent/agents and the doc updated, Checkin the changes and Submit a PR using your github tools
- Once the PR is merged move the Issue to `Done` with the a retrospective comment which should include.
  1. A brief description of what was done
  2. Any changes from what was planned in the ticket
  3. Any issues faced during the implementation along with what was done to fix it

---
<!-- Generated and maintained by agents-md (https://github.com/eugeniughelbur/agents-md).
     Content INSIDE `agents-md:begin/end` markers is refreshed on re-run, unless you edited it:
     an edited section is kept as you left it. Empty a section (keep its markers) to regenerate it.
     Everything OUTSIDE the markers (including ## Notes) is yours and is preserved. -->
