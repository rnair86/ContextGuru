# Spec Delta: Support for Antigravity, OpenCode, Grok Build and Muse Code

*   **Author:** rnair86
*   **Status:** proposed
*   **Date:** 2026-12-19
*   **Version:** 0.2.0
*   **Issue:** #43
*   **Original spec:** `docs/designs/contextguru.md` (Status: Implemented)

This is a delta spec. It covers only what changes. Everything else (store, tools, template, project resolution, boundaries) is inherited from the original spec and `AGENTS.md`.

## Objective

`contextguru install --agent` supports `claude`, `codex` and `cursor`. This change adds four more coding agents so a handoff saved in any supported agent can be read in any other:

*   `antigravity` (Google Antigravity IDE and CLI)
*   `opencode` (OpenCode)
*   `grok` (xAI Grok Build CLI)
*   `muse` (Meta Muse Code CLI), after a research spike

Cursor stays. The issue says "grok build (formerly cursor)", which is wrong: Grok Build is a separate xAI product. `--agent cursor` must keep working exactly as today.

The user is a developer who switches between coding agents. Success means one `install` command per agent registers the MCP server and the four `cg-*` commands, and one `uninstall` command removes only what ContextGuru added.

## Current Behavior

See the installer section of `docs/designs/contextguru.md`.

*   `AgentTargets.For(agent, baseFolder)` (`src/ContextGuru.Core/Install/AgentTargets.cs`) is a `switch` with one arm per agent. It returns an `AgentTarget` that holds the config path, config format (Json or Toml), command folder, file extension, argument placeholder, tool-name format, managed marker and skill layout flag.
*   `AgentInstaller` (`src/ContextGuru.Infrastructure/Install/AgentInstaller.cs`) picks a registrar by `ConfigFormat`. `JsonAgentConfigRegistrar` writes `mcpServers.contextguru = { "command": "contextguru", "args": [] }`. `CodexCliConfigRegistrar` runs `codex mcp add` because Codex owns its TOML.
*   `Installer.Run` (`src/ContextGuru/Install/Installer.cs`) hardcodes `claude|codex|cursor` in both the usage text and the argument pattern.
*   All registrars write atomically, keep a backup when changing a file they did not create, and leave unrelated keys alone.

## Assumptions

Facts below come from web searches and are not yet verified on real installs. Each is checked by the spike ticket before the related install ticket is built.

1.  **Antigravity** reads MCP servers from `~/.gemini/config/mcp_config.json` (global) and `<workspace>/.agents/mcp_config.json` (project). Entries use `command` and `args`, with optional `env`, `cwd` and `disabled`. The top-level key is assumed to be `mcpServers`.
2.  **OpenCode** reads `~/.config/opencode/opencode.json` and a project `opencode.json`. A local server is `mcp.<name> = { "type": "local", "command": [ ... ] }` where `command` is an array that includes the program and its arguments. Custom commands live in a `commands/` folder under `.opencode/`. The v2 docs use a different shape (`mcp.servers`); this spec targets the current v1 shape and records v2 as deferred.
3.  **Grok Build** reads `~/.grok/config.toml` and a repo `.grok/config.toml`. A server is a TOML table with `command` and `args`. Skills act as slash commands. `grok inspect` lists what Grok discovered, which gives a way to verify an install.
4.  **Muse Code** may not support MCP. Sources disagree. It reads a skills folder. Nothing here is official.
5.  The installer targets the **global** (user-level) config for each agent, matching the current behavior for the existing three. Project-level config is out of scope.
6.  All agents start the server in the project folder or support roots, as for Cursor and Codex today. If an agent does not, the `projectPath` argument and working folder cover it.

## New Behavior

After this change, for each new agent `A` in `{antigravity, opencode, grok, muse}`:

*   `contextguru install --agent A` registers the `contextguru` server in `A`'s global config and writes the four command files (or skills) in `A`'s command location, each carrying the managed marker.
*   `contextguru uninstall --agent A` removes the `contextguru` entry and only the marked command files. Unmarked files and unrelated config keys stay.
*   Re-running install changes nothing when the result already matches. A config that cannot be parsed stops everything before any write, exactly as today.
*   `contextguru install --agent <unknown>` prints a usage line listing every supported agent and exits 2.

### Design change: registrar flexibility (needs approval)

The JSON registrar hardcodes the `mcpServers` key and the `{command, args}` entry shape. That fits Cursor, Claude Code and likely Antigravity. It does **not** fit OpenCode (`mcp` key, `type: "local"`, `command` as an array).

Options:

*   **A. Parameterize the JSON registrar (recommended).** Give it a small description of the server key path and a function that builds the entry. One registrar, one set of safety behavior (strict UTF-8, duplicate keys rejected, atomic write, backup, concurrent-edit check). OpenCode and Antigravity become configuration, not new code paths.
    *   Cost: the registrar's tests grow, and a mistake in the shared code touches all JSON agents.
*   **B. Add a separate `OpenCodeConfigRegistrar`.** Isolated, no risk to existing agents.
    *   Cost: copies the parse, backup and atomic-write logic, so the safety rules must be kept in sync by hand.

### Design question: Grok TOML

Grok's config is TOML and no TOML package is approved. Options, to be decided after the spike:

*   **A. Use a `grok` CLI command to add and remove the server**, if one exists, like Codex. No TOML parsing in our code.
*   **B. Add a TOML package.** Needs explicit approval per `AGENTS.md`.
*   **C. Hand-write a minimal editor** for the single `[mcp_servers.contextguru]` table. Highest risk of corrupting a user's file.

Recommendation: A if the CLI supports it, otherwise B.

## Per-Agent Summary

| Agent | Config file (global) | Server entry | Commands | Registrar |
|---|---|---|---|---|
| antigravity | `~/.gemini/config/mcp_config.json` | `mcpServers.contextguru = {command, args}` | To confirm in spike (workflows or skills) | Json (parameterized) |
| opencode | `~/.config/opencode/opencode.json` | `mcp.contextguru = {type: "local", command: ["contextguru"]}` | `~/.config/opencode/commands/cg-*.md`, to confirm | Json (parameterized) |
| grok | `~/.grok/config.toml` | TOML table, `command = "contextguru"`, `args = []` | Skills layout, to confirm | CLI or package (decision pending) |
| muse | Unknown | Unknown | Skills folder | Pending spike |

Command naming follows the existing rule: Claude and Cursor use `/name`, Codex uses `$name`. Each new agent's tool-name format and argument placeholder (`ArgsPlaceholder`, `ToolName`) are confirmed in the spike, because agents without an argument placeholder need the command body to say exactly what to pass.

## Commands

```
Restore: dotnet restore
Build:   dotnet build ContextGuru.slnx -c Release
Test:    dotnet test ContextGuru.slnx -c Release --no-build
One class: dotnet test tests/ContextGuru.Tests -c Release --filter "FullyQualifiedName~InstallerTests"
Format:  dotnet format ContextGuru.slnx --verify-no-changes
Local build: pwsh -File local/build.ps1
Install agent: contextguru install --agent antigravity|opencode|grok|muse
```

## Project Structure

No new projects. Changes land in existing files:

```
src/ContextGuru.Core/Install/AgentTargets.cs        new switch arms, agent name list
src/ContextGuru.Infrastructure/Install/             registrar changes (JSON parameterization, Grok strategy)
src/ContextGuru/Install/Installer.cs                usage and argument pattern from one agent list
tests/ContextGuru.Tests/InstallerTests.cs           per-agent install and uninstall tests
tests/ContextGuru.Tests/TemplateTests.cs            per-agent command rendering
README.md, AGENTS.md, docs/designs/contextguru.md   supported-agent lists
```

## Code Style

Unchanged: C# on `net10.0`, file-scoped namespaces, nullable, `TreatWarningsAsErrors`, `dotnet format` enforced, CRLF line endings. Keep it simple and avoid defensive code. Example of the expected style for a new target arm:

```csharp
"antigravity" => new(agent, Path.Combine(baseFolder, ".gemini", "config", "mcp_config.json"), ConfigFormat.Json,
    Path.Combine(baseFolder, ".gemini", "antigravity", "global_workflows"), ".md", "the text after the command name", "contextguru-{0}", ManagedMarker),
```

(The command folder above is a placeholder until the spike confirms it.)

## Testing Strategy

*   xUnit v2 in `tests/ContextGuru.Tests`. Every new agent gets the same cases the existing three have: install writes config and commands, install is idempotent, unrelated keys survive, uninstall removes only marked files and the one entry, unparseable config changes nothing and exits 1.
*   Tests use a temporary base folder and never touch a real agent configuration.
*   A test that cannot set up must fail, not return.
*   Tests that need a real agent CLI (Grok, if option A) carry a category trait like `CodexCli`, set the agent's home folder variable, and are not run against real configs.
*   Each change is checked by disabling the feature and confirming the new test fails.
*   Build, tests and format check must pass. Warnings are errors.

## Boundaries

Inherited from `AGENTS.md`. Deltas only:

*   **Always:** confirm each agent's real config path and entry shape on the actual CLI before writing its install code. Keep `--agent claude|codex|cursor` behavior unchanged.
*   **Ask first:** adding a TOML package, the registrar redesign (option A or B above), and any change to the command names or tool names.
*   **Never:** write to a real agent configuration in tests, install code that guesses a config shape that was not verified, or drop Cursor.

## Success Criteria

1.  `contextguru install --agent antigravity|opencode|grok` writes a valid config entry and four command files; `uninstall` removes exactly those and nothing else.
2.  For each of those agents, a handoff saved in it is returned by `get_context` from Claude Code, Codex or Cursor, and the reverse. Checked by hand on Windows once per agent, with the result recorded in `private/`.
3.  Muse Code: the spike ticket records whether MCP is supported and the config format, with evidence from the real CLI. The install ticket exists only if the answer is yes (or, if skills-only works, if a user-approved scope is written).
4.  `install --agent cursor|claude|codex` output and files are byte-identical to before this change (existing tests unchanged and passing).
5.  An unknown `--agent` value prints usage listing all supported agents and exits 2.
6.  All tests pass, format check is clean, and the agent list exists in one place in code.

## Out of Scope (Deferred)

*   Project-level (per-repo) config for any agent. Deferred: global config matches the existing three.
*   OpenCode v2 config schema. Deferred until v2 is the default.
*   `install --all` and auto-detecting which agents are installed. Deferred: not requested.
*   Linux and macOS testing. Deferred: v1 is Windows-tested only.
*   Replacing Cursor. Rejected: Grok Build is a separate product.

## Open Questions

1.  Does Muse Code support MCP at all? (Spike answers.)
2.  What are the real command or skill formats for Antigravity, OpenCode, Grok Build and Muse Code, and do they accept arguments?
3.  Does the `grok` CLI have an `mcp add` command? This decides the Grok registrar.
4.  Does Antigravity use the `mcpServers` key, and which of the two paths is current (`~/.gemini/config/` vs `~/.gemini/antigravity/`)?
5.  Registrar redesign: option A (parameterize) or B (separate OpenCode registrar)?
6.  Is a short agent name like `grok` and `muse` acceptable for `--agent`, or should it be `grok-build` and `muse-code`?

## Proposed Ticket Breakdown

Created with `write-ticket` only after this spec is approved.

1.  Refactor: one agent list drives `Installer` usage, argument pattern and `AgentTargets` (no behavior change).
2.  Spike: confirm config and command formats on real CLIs for all four agents, and answer the Muse Code MCP question.
3.  Antigravity: install and uninstall.
4.  OpenCode: install and uninstall (includes the registrar change).
5.  Grok Build: install and uninstall (TOML strategy from the spike).
6.  Muse Code: install and uninstall (written after the spike, only if feasible).
7.  Docs: README, `AGENTS.md` and design doc supported-agent lists.

Order: 1 and 2 first, then 3, 4 and 5 in parallel, then 6, then 7.
