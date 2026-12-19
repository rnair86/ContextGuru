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
*   `muse` (Meta Muse Code CLI)

Cursor stays. The issue says "grok build (formerly cursor)", which is wrong: Grok Build is a separate xAI product. `--agent cursor` must keep working exactly as today.

The user is a developer who switches between coding agents. Success means one `install` command per agent registers the MCP server and makes the four `cg-*` commands available (by writing them, unless Open Question 1 decides the shared skill folders are enough), and one `uninstall` command removes only what ContextGuru added.

## Current Behavior

See the installer section of `docs/designs/contextguru.md`.

*   `AgentTargets.For(agent, baseFolder)` (`src/ContextGuru.Core/Install/AgentTargets.cs`) is a `switch` with one arm per agent. It returns an `AgentTarget` that holds the config path, config format (Json or Toml), command folder, file extension, argument placeholder, tool-name format, managed marker and skill layout flag.
*   `AgentInstaller` (`src/ContextGuru.Infrastructure/Install/AgentInstaller.cs`) picks a registrar by `ConfigFormat`. `JsonAgentConfigRegistrar` writes `mcpServers.contextguru = { "command": "contextguru", "args": [] }`. `CodexCliConfigRegistrar` runs `codex mcp add` because Codex owns its TOML.
*   `Installer.Run` (`src/ContextGuru/Install/Installer.cs`) builds its usage text and its `--agent` check from `AgentTargets.Names` (done in #44, merged). Adding an agent means adding a name there and an arm in `AgentTargets.For`.
*   All registrars write atomically, keep a backup when changing a file they did not create, and leave unrelated keys alone.

## Assumptions

Spike #45 (2026-12-19) checked these against the tools installed on the author's Windows machine and the tools' own bundled or official docs. "Verified" means seen on a real install. Notes with commands and paths are kept in `private/spike-agent-support.md` (not published).

1.  **Antigravity** (agy 1.6.1, verified). Global MCP config is `~/.gemini/config/mcp_config.json` with the top-level key `mcpServers`; stdio entries take `command`, `args`, `env`. `agy mcp add [flags] <name> <command> [args...]` also exists (flags go before the name). Skills are `SKILL.md` folders (frontmatter `name`, `description`) discovered under `~/.gemini/config/` globally and `.agents/skills/` per workspace (from agy's bundled docs). On this machine `~/.gemini/config/skills/<name>/SKILL.md` already holds the author's own skills (symlinked folders), so the layout is real; that Antigravity activates a skill from it by name was not exercised, and no slash or argument syntax was found. No slash command or argument placeholder is documented for skills.
2.  **OpenCode** (v2.6.4, verified). The installed version uses the **v2** schema, so the earlier v1 assumption was wrong: a server is `mcp.servers.<name> = { "type": "local", "command": ["contextguru"] }` in `~/.config/opencode/opencode.json(c)`. `opencode mcp add <name> --global -- <command>` writes it. Custom commands are `~/.config/opencode/commands/<name>.md`; the body is the prompt and `$ARGUMENTS` is the placeholder. Skills are also read from `~/.claude/skills`.
3.  **Grok Build** (1.0.112, verified). `grok mcp add <name> -- <command>` (`--scope user` by default) writes `[mcp_servers.<name>]` with `command`, `args`, `env` to `~/.grok/config.toml`. Grok also loads MCP servers from `~/.claude.json` and `.mcp.json`, and skills and commands from `.grok`, `.agents`, `.claude` and `.cursor` folders by default. `grok inspect` on this machine already lists the `contextguru` server (from `~/.claude.json`) and the four `cg-*` skills. With `GROK_HOME` pointing at a throwaway folder, `grok mcp add contextguru -- contextguru` wrote `[mcp_servers.contextguru]` with `command = "contextguru"`, `args = []`, `enabled = true` to `<GROK_HOME>/config.toml`, and the real config was untouched (hash compared). User skills live in `~/.grok/skills/<name>/SKILL.md`. A skill with `user-invocable: true` becomes a slash command; `$ARGUMENTS` and an `argument-hint` frontmatter field are supported.
4.  **Muse Code** (1.5.1, verified; docs at dev.meta.ai/docs/muse-code). MCP is supported. Settings are `~/.config/muse/settings.json` with a numeric `schema_version`. The real file stores servers under **`mcpServers`**, while the official docs show `mcp_servers`, so the file shape is not safe to hand-write. `muse mcp add <name> [-e KEY=VALUE] -- <command> [args]` (default `--user`) writes the entry, and `muse mcp list` and `muse mcp get <name>` read it. Run with `XDG_CONFIG_HOME` pointing at a throwaway folder, `muse mcp add contextguru -- contextguru` produced `{"mcpServers": {"contextguru": {"type": "stdio", "command": "contextguru"}}, "schema_version": 1}` in `<XDG_CONFIG_HOME>/muse/settings.json`, and the real settings file was untouched (hash compared). `muse mcp add` refuses a name that already exists, so install must check with `muse mcp get` first. Muse does **not** read `~/.claude.json`: on this machine `muse mcp list` shows only `atlassian` and `github`, not `contextguru`. It does load skills from `~/.agents/skills`: `muse skills list` shows the four `cg-*` skills written by the Codex install.
5.  The installer targets the **global** (user-level) config for each agent, matching the current behavior for the existing three. Project-level config is out of scope.
6.  **Not verified by spike #45:** that each new agent starts the server in the project folder or supports MCP roots, as Cursor and Codex do today. If an agent does not, the `projectPath` argument and working folder cover it. Each install ticket (#46 to #49) checks this for its agent.
7.  **Throwaway config folders for tests.** Verified on this machine: `CODEX_HOME` for Codex (already used by the existing tests), `GROK_HOME` for Grok, and `XDG_CONFIG_HOME` for Muse Code (real configs were hash-compared before and after). **Not verified:** OpenCode and Antigravity (their CLIs may write the real config). CLI-backed tests and hand checks must not run for those two until a redirect is confirmed.

## New Behavior

After this change, for each new agent `A` in `{antigravity, opencode, grok, muse}`:

*   `contextguru install --agent A` registers the `contextguru` server in `A`'s global config and, unless Open Question 1 decides the shared skill folders are enough, writes the four command files (or skills) in `A`'s command location, each carrying the managed marker.
*   `contextguru uninstall --agent A` removes the `contextguru` entry and only the marked command files. Unmarked files and unrelated config keys stay.
*   Re-running install changes nothing when the result already matches. A config that cannot be parsed stops everything before any write, exactly as today.
*   `contextguru install --agent <unknown>` prints a usage line listing every supported agent and exits 2.

### Design change: registrar flexibility (needs approval)

The JSON registrar hardcodes the `mcpServers` key and the `{command, args}` entry shape. That fits Cursor, Claude Code and Antigravity (verified). It does **not** fit OpenCode v2 (`mcp.servers` key path, `type: "local"`, `command` as an array), and Muse Code's settings file carries a `schema_version` and its own server shape.

The spike found that OpenCode, Grok Build, Muse Code and Antigravity all ship an `mcp add` command, like Codex. That gives three options:

*   **A. Use each agent's own CLI to add and remove the server (recommended for OpenCode, Grok and Muse Code).** Follow `CodexCliConfigRegistrar`: find the CLI on the PATH by hand, run `mcp add` and `mcp remove`, back up and drop the backup if unchanged. No config-shape knowledge, no TOML parsing, and it survives schema changes. Cost: needs the CLI installed, and each CLI's remove command and exit codes must be checked (Grok `remove` exits 1 when the name is missing).
*   **B. Use the existing JSON registrar, unchanged.** One registrar, one set of safety behavior (strict UTF-8, duplicate keys rejected, atomic write, backup, concurrent-edit check). It works only where the file shape already matches, which is Antigravity. Parameterizing it for OpenCode or Muse Code is possible but rejected: more shared code to get wrong, for shapes the CLIs already own.
*   **C. Hand-write a TOML editor or add a TOML package for Grok.** Only needed if no CLI exists. Rejected: the Grok CLI exists.

Recommendation: **A** for OpenCode, Grok and Muse Code (their config shapes are the most likely to change, and Muse's real file already differs from its docs; each CLI owns its file); **B** for Antigravity only. Antigravity has the same `mcpServers` shape as Cursor, so the existing JSON registrar needs no change, and using its CLI instead would add a runtime dependency for no gain. This removes the registrar redesign from the OpenCode ticket and shares one CLI-registrar pattern across three agents (see `CodexCliConfigRegistrar`).

### Design question: do the new agents need their own command files?

Grok Build and Muse Code load skills from `~/.agents/skills`, `~/.claude/skills` and similar folders by default, and OpenCode reads `~/.claude/skills`. On the author's machine `grok inspect` already shows the four `cg-*` skills and the `contextguru` server from the existing Claude and Codex installs. So for these agents:

*   The MCP registration is the missing piece for Muse Code (it does not read `~/.claude.json`). Grok already loads the server from `~/.claude.json` when Claude Code is installed, so a native Grok registration matters for users without it; whether Grok merges or duplicates the same server from two sources was not tested. The commands may already work if the Codex or Claude install exists.
*   A clean machine with only a new agent installed has no shared skills. Option (a) below would leave that user with a registered server and no commands.
*   A native install could write the Codex skill layout (`~/.agents/skills/cg-*/SKILL.md`), which is already shared and already marked as managed. But the templates are rendered per agent: `TemplateRenderer` fills in the agent's `ToolName` format, and Codex uses the bare name `{0}` while Grok needs `contextguru__{0}` and Muse Code needs `mcp__contextguru__{0}`. A shared file rendered for Codex therefore names tools Grok and Muse may not find (whether they resolve a bare name was not tested). Writing a second, correctly rendered copy under an agent's own folder would create duplicate `cg-*` commands.

This must be decided before tickets #47 to #49 are started: see Open Questions.

## Per-Agent Summary

| Agent | Config file (global) | Server entry | Commands | Registrar |
|---|---|---|---|---|
| antigravity | `~/.gemini/config/mcp_config.json` (verified) | `mcpServers.contextguru = {command, args}` (verified) | Skills: `~/.gemini/config/skills/cg-*/SKILL.md` (folder layout seen with the author's own skills; activation by name not exercised, see Assumption 1). No slash or argument placeholder documented. | Json (existing shape) |
| opencode | `~/.config/opencode/opencode.json(c)` (v2.6.4, verified) | `mcp.servers.contextguru = {type: "local", command: ["contextguru"]}` | `~/.config/opencode/commands/cg-*.md`, `$ARGUMENTS` placeholder | `opencode mcp add --global` CLI |
| grok | `~/.grok/config.toml` (verified) | `[mcp_servers.contextguru]`, `command`, `args` | Skills at `~/.grok/skills/<name>/SKILL.md`, frontmatter `name`, `description`, optional `argument-hint`, `user-invocable: true` for a slash command; already discovers `~/.claude` and `~/.agents` | `grok mcp add` CLI |
| muse | `~/.config/muse/settings.json` (verified, key is `mcpServers`) | `mcpServers.contextguru = {type: "stdio", command: "contextguru"}` plus `schema_version: 1`, written by `muse mcp add contextguru -- contextguru` (verified in a throwaway `XDG_CONFIG_HOME`) | Skills from `~/.agents/skills` (verified: `cg-*` already listed) | `muse mcp add` CLI |

Command naming follows the existing rule: Claude and Cursor use `/name`, Codex uses `$name`. The argument placeholder (`ArgsPlaceholder`) is `$ARGUMENTS` for OpenCode and Grok (verified in their docs). For Antigravity and Muse Code none is documented, so the command body must say exactly what to pass, as for Codex and Cursor. The MCP tool-name format (`ToolName`, for example `mcp__contextguru__{0}` for Claude): the docs give `server__tool` for Grok (`contextguru__save_context`) and `mcp__server__tool` for Muse Code (`mcp__contextguru__save_context`). Antigravity and OpenCode documented no format, so each install ticket confirms the name by listing the agent's tools after registering the server (`grok mcp list-tools`, `/mcp` in Muse). This is a known gap of the spike, to be closed before the command templates for these agents are written.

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
src/ContextGuru.Infrastructure/Install/             new CLI registrars (OpenCode, Grok, Muse), reusing the CodexCliConfigRegistrar pattern
tests/ContextGuru.Tests/InstallerTests.cs           per-agent install and uninstall tests
tests/ContextGuru.Tests/TemplateTests.cs            per-agent command rendering
README.md, AGENTS.md, docs/designs/contextguru.md   supported-agent lists
```

## Code Style

Unchanged: C# on `net10.0`, file-scoped namespaces, nullable, `TreatWarningsAsErrors`, `dotnet format` enforced, CRLF line endings. Keep it simple and avoid defensive code. Example of the expected style for a new target arm:

```csharp
"antigravity" => new(agent, Path.Combine(baseFolder, ".gemini", "config", "mcp_config.json"), ConfigFormat.Json,
    Path.Combine(baseFolder, ".gemini", "config", "skills"), ".md", "the text after the skill name", "{0}", ManagedMarker, UsesSkillLayout: true),
```

(The tool-name format `"{0}"` and the argument wording are placeholders: the install ticket confirms them, see Per-Agent Summary. Antigravity's docs list only `~/.gemini/config/` as its global skill location, so it likely needs its own skill copy (unverified); Open Question 1 covers OpenCode, Grok and Muse Code only.)

## Testing Strategy

*   xUnit v2 in `tests/ContextGuru.Tests`. Every new agent gets the same cases the existing three have: install writes config and commands, install is idempotent, unrelated keys survive, uninstall removes only marked files and the one entry, unparseable config changes nothing and exits 1.
*   Tests use a temporary base folder and never touch a real agent configuration.
*   A test that cannot set up must fail, not return.
*   Tests that need a real agent CLI (OpenCode, Grok and Muse Code, under option A) carry a category trait like `CodexCli` and set the agent's home folder variable so the real config is never touched. A CLI whose redirect variable is not confirmed (Assumption 7) gets no such test until it is.
*   Each change is checked by disabling the feature and confirming the new test fails.
*   Build, tests and format check must pass. Warnings are errors.

## Boundaries

Inherited from `AGENTS.md`. Deltas only:

*   **Always:** confirm each agent's real config path and entry shape on the actual CLI before writing its install code. Keep `--agent claude|codex|cursor` behavior unchanged.
*   **Ask first:** adding a TOML package, the registrar redesign (option A or B above), and any change to the command names or tool names.
*   **Never:** write to a real agent configuration in tests, install code that guesses a config shape that was not verified, or drop Cursor.

## Success Criteria

1.  `contextguru install --agent antigravity|opencode|grok|muse` registers the `contextguru` MCP server, and writes command files only where Open Question 1 decides they are needed (Antigravity always writes its own skills under `~/.gemini/config/skills`, layout unverified, see Assumption 1); `uninstall` removes exactly what install added and nothing else.
2.  For each of those agents, a handoff saved in it is returned by `get_context` from Claude Code, Codex or Cursor, and the reverse. Checked by hand on Windows once per agent, with the result recorded in `private/`.
3.  Muse Code is registered through `muse mcp add`, and the four `cg-*` commands are available in it (they already are through `~/.agents/skills`).
4.  `install --agent cursor|claude|codex` output and files are byte-identical to before this change (existing tests unchanged and passing).
5.  An unknown `--agent` value prints usage listing all supported agents and exits 2.
6.  All tests pass and the format check is clean. The agent list already exists in one place in code (`AgentTargets.Names`, #44).

## Out of Scope (Deferred)

*   Project-level (per-repo) config for any agent. Deferred: global config matches the existing three.
*   OpenCode v1 config schema (`mcp.<name>`). Deferred: the installed OpenCode is v2, and using its own `mcp add` command avoids needing either shape.
*   `install --all` and auto-detecting which agents are installed. Deferred: not requested.
*   Linux and macOS testing. Deferred: v1 is Windows-tested only.
*   Replacing Cursor. Rejected: Grok Build is a separate product.

## Open Questions

Answered by spike #45 (see Assumptions): Muse Code supports MCP and has `muse mcp add`; Grok has `grok mcp add`; OpenCode has `opencode mcp add --global`; Antigravity uses `mcpServers` in `~/.gemini/config/mcp_config.json`; installed OpenCode is v2.

Still open, for the user:

1.  **Own command files or reuse?** Grok Build and Muse Code (and OpenCode, for skills) already read `~/.claude/skills`, `~/.agents/skills` and similar folders, and Grok already lists the four `cg-*` skills here. Should the new agents (a) register only the MCP server and rely on the shared skill folders, (b) also write native command files rendered with the agent's own tool-name format into the agent's own folder, or (c) write the shared Codex skill layout? Three risks decide this. First, (a) leaves a clean machine with a registered server and no commands. Second, (c) writes the shared folder `~/.agents/skills/cg-*`, which the Codex install owns: any ownership rule (for example, delete only when no other consuming agent remains installed) makes uninstall of one agent depend on the others, and a rule where only Codex writes the files reproduces (a)'s clean-machine failure. Third, the shared files carry Codex's bare tool name, which differs from Grok and Muse (see Per-Agent Summary), so (c) is only safe if a portable template is first verified to work in all consumers. Recommendation: **(b)** for Grok and OpenCode, which have their own command or skill folders (`~/.grok/skills`, `~/.config/opencode/commands`), so each uninstall removes only that agent's own marked files and the tool name is correct. Muse Code's own skill folder was not found, so Muse needs either a verified own folder or (a) with a documented prerequisite; decide in #49. Muse option (a) is accepted only if all four `cg-*` commands are shown to invoke the tools successfully from the shared copies (listing them is not enough, because of the tool-name difference). Duplicate `cg-*` entries when a shared copy also exists were not tested, so each ticket must show, in both install orders (agent first, then Codex or Claude, and the reverse), which copy the agent selects, that it invokes the tools, and what uninstall leaves behind. This changes the scope of #47, #48 and #49; Antigravity (#46) is not affected.
2.  **Registrar approach:** option A (agent CLI) for OpenCode, Grok and Muse Code, option B (existing JSON registrar) for Antigravity, as recommended above. Confirm.
3.  **Names:** `--agent grok` and `muse`, or `grok-build` and `muse-code`?
4.  **Hand check:** saving in one new agent and reading in another was not run, because it edits real agent configuration. Run it per agent in the install tickets, only with a verified throwaway config folder (Assumption 7). For OpenCode and Antigravity that means confirming a redirect first, or using a disposable user account.
5.  **Registrar selection:** `AgentInstaller` picks a registrar by `ConfigFormat` today (`src/ContextGuru.Infrastructure/Install/AgentInstaller.cs`), one per format. Three new CLI registrars (OpenCode, Grok, Muse) cannot share one format key, so the selection must change, for example to a lookup by agent name. This is a design change that needs approval before #47 to #49.

(OpenCode v1 is decided, not open: it is deferred, see Out of Scope.)

## Proposed Ticket Breakdown

Created with `write-ticket` only after this spec is approved.

1.  Refactor: one agent list drives `Installer` usage, argument pattern and `AgentTargets` (done, #44).
2.  Spike: confirm config and command formats on real CLIs for all four agents (done, #45; this document records the result).
3.  Antigravity: install and uninstall (#46), using the existing JSON registrar.
4.  OpenCode: install and uninstall (#47), using `opencode mcp add --global`.
5.  Grok Build: install and uninstall (#48), using `grok mcp add`.
6.  Muse Code: install and uninstall (#49), using `muse mcp add`.
7.  Docs: README, `AGENTS.md` and design doc supported-agent lists (#50).

Order: 3 (#46) is independent. #47 to #49 depend on a prerequisite not yet ticketed: the change from selecting the registrar by `ConfigFormat` to selecting it by agent name (Open Question 5), done once in `AgentInstaller` so the three tickets do not each invent their own. Create that ticket after Open Question 5 is approved, then run #47, #48 and #49 (they can then be parallel), then 7 (#50). Tickets #47 to #49 also need decisions on Open Questions 1, 2 and 3, and their text must be updated to match the CLI approach and the shared-skill finding.

Acceptance checks the Grok ticket (#48) must include: install when `~/.claude.json` already registers `contextguru` (coexistence, no duplicate or conflict), and uninstall of Grok leaves the Claude registration and tools untouched.
