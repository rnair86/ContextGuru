# ContextGuru

A local MCP server that stores short coding-agent handoffs in a shared SQLite file. Save a handoff in Claude Code, Codex, Cursor, Antigravity, OpenCode, Grok Build or Muse Code and read it back in any of them.

It is a .NET tool (`contextguru`) that talks to the agent over stdio. The database stays on your machine. The agent may send a handoff to its model.

## Prerequisites

- Windows
- .NET 10 SDK
- PowerShell 7.4 or newer
- The .NET tools folder (`%USERPROFILE%\.dotnet\tools`) on PATH, so agents and `install.ps1` find `contextguru`
- The agent's own CLI on PATH to install `--agent codex`, `opencode`, `grok` or `muse` (`codex`, `opencode`, `grok`, `muse`). `claude`, `cursor` and `antigravity` need no CLI. The tests that `local/build.ps1` runs also need `codex`

## Build and install

```powershell
local/build.ps1        # restore, build, test, format check
local/install.ps1      # build.ps1, then pack and install as a global tool, then --doctor
local/test-install.ps1 # pack and install into an isolated temp tool path, then --doctor
```

All three scripts stop at the first failing step. `install.ps1` replaces any installed `ContextGuru` global tool with the version in `src/ContextGuru/ContextGuru.csproj`.

`test-install.ps1` is an isolated check. It packs into a temporary feed, installs with `--tool-path` into a temporary folder, and runs the installed `contextguru --doctor` against a temporary database. It checks that the fresh database reports `write test: skipped` and that installing from an empty feed fails. No global tool or real database is touched.

Before upgrading, close the agents that use ContextGuru. If a running server holds the tool, the uninstall step fails and the script stops. If any step fails, fix the cause and run `install.ps1` again.

## Register with an agent

The agent is `claude`, `codex`, `cursor`, `antigravity`, `opencode`, `grok` or `muse`.

```powershell
contextguru install --agent claude
contextguru install --all --dry-run
contextguru install --all
contextguru uninstall --agent claude
```

`install` adds the MCP server entry and the four command files. Run it again after upgrading the tool. `uninstall` removes the `contextguru` server entry (whoever wrote it) and the marked command files, and leaves the database.

`install --all --dry-run` is read-only. It detects supported agents using the same checks as `agents --list` and prints each target's config path, command paths, backup policy (`.bak`, `.bak.1`, `.bak.2`), and the Codex rewrite warning without changing files or running agent CLIs. With no detected agents it prints `No detected agents.` and exits 0. Passing `--agent` with `--all --dry-run` prints usage and exits 2.

`install --all` installs ContextGuru for every detected agent (skipping `unknown` evidence) using the same per-agent installer and backup behavior. If one target fails, it prints the failing target error to stderr, continues with the remaining targets, and exits 1. With no detected agents it prints `No detected agents.` and exits 0. Passing `--agent` with `--all` prints usage and exits 2.

`install` and `uninstall` copy an existing agent configuration to `<file>.bak` (then `.bak.1`, `.bak.2`) before they change it. For Codex they run `codex mcp add` and `codex mcp remove`, which rewrite every `[mcp_servers.*]` table in `~/.codex/config.toml` and can drop comments and keys they do not know. The backup keeps the original. Grok Build is registered the same way through `grok mcp add`. Muse Code and OpenCode use their own CLI too (`muse mcp add`, `opencode mcp add --global`), and OpenCode uninstall edits its `opencode.json` because it has no remove command. OpenCode install and uninstall are refused when `opencode.jsonc` exists.

## Detect installed agents

```powershell
contextguru agents --list
```

This read-only check prints one line per detected agent with the evidence. Claude Code (`claude`), Antigravity (`agy`), Codex, OpenCode, Grok Build and Muse Code are checked for their CLI on PATH first; when found, the line is `cli <path>`. Otherwise their configuration file is checked, as for Cursor: `config <path>`. Each agent is reported once. If evidence exists but cannot be read, the line reports `unknown` with the path and reason. With no evidence it prints nothing and exits 0.

## Commands

| Action | Claude Code, Cursor and OpenCode | Codex |
| :--- | :--- | :--- |
| Save a handoff | `/cg-save-context [name]` | `$cg-save-context [name]` |
| Read a handoff | `/cg-get-context [name]` | `$cg-get-context [name]` |
| List handoffs | `/cg-list-contexts` | `$cg-list-contexts` |
| Remove a handoff | `/cg-remove-context {name}` | `$cg-remove-context {name}` |

Antigravity, Grok Build and Muse Code get the same four `cg-*` commands as skills in their own skills folders. Exact invocation syntax in those three has not been hand-checked, so see each agent's skill list.

Handoffs belong to a project: the nearest git repository above the folder the agent was started in, or that folder if there is none.

`contextguru handoffs --list` lists the current project's handoffs in the terminal, newest first, without bodies. Each line is `<name>  <source agent or ->  <yyyy-MM-dd HH:mm:ss>  <summary>` with the timestamp in UTC, and control characters in stored text are replaced with spaces. With no handoffs it prints `No handoffs found.` and exits 0. If the database cannot be read it prints the error to stderr and exits 1.

`contextguru handoffs --show [name]` prints one handoff in the terminal: a header line (`<name>  <source agent or ->  <yyyy-MM-dd HH:mm:ss>` in UTC), the summary, then the body between its `<<<HANDOFF ... BEGIN>>>` and `<<<HANDOFF ... END>>>` markers. With no name it shows the latest handoff. Control characters in stored text are replaced with spaces, except newlines and tabs in the body are kept. If no handoff is found it prints `No handoff named '<name>' found.` (or `No handoffs found.` with no name) to stderr and exits 1. If the database cannot be read it prints the error to stderr and exits 1.

`contextguru handoffs --search <query>` searches the current project's handoffs whose name, summary or body contains the query as a literal, case-sensitive substring (`%` and `_` are ordinary characters). It prints the matching metadata in the same line format as `--list`, newest first, without bodies. With no matches it prints `No handoffs found.` and exits 0. Exactly one non-blank query is required; a missing, blank or extra argument prints usage to stderr and exits 2. If the database cannot be read it prints the error to stderr and exits 1.

When saving a handoff for a Git repository with a commit, ContextGuru appends a server-derived `## Git revision (v1)` section with the full commit ID, branch name (omitted on detached `HEAD`), and changed paths from NUL-delimited `git status`. Staged plus unstaged edits are deduplicated, untracked files and both rename endpoints are included, and ignored files and file contents are excluded. Clean trees report `- Changed paths: none`, failed or unparseable status reports `- Changed paths: unknown`, and overflow is marked with `  - ... (truncated)`. If the section header and changed-paths line would push the body past the 20,000-character limit, the section is omitted and `save_context` returns a `warning`. See `docs/designs/contextguru.md` for flags, caps, and clean-filter caveats. Callers cannot supply `## Git revision (v1)` directly.

When `get_context` finds a handoff, the result also carries `suggestions`: the project's other handoffs (name, summary, updated time, source agent, branch, and `matches_current_branch`), without their bodies. Handoffs saved on the exact current branch rank first, newest first, ahead of unrelated recent work; the returned handoff itself is unchanged and excluded. The branch is read from the saved `## Git revision (v1)` section, so a handoff saved before that section existed reports no branch. When the current branch cannot be determined (for example on a detached `HEAD` or with no Git repository), suggestions fall back to plain project order, newest first, with no matches flagged.

A found `get_context` result also carries `git_drift`, comparing the commit saved in the handoff's Git revision section with current `HEAD` using ancestry checks: `unchanged` when both commits are equal (branch name does not matter), `advanced` with `ahead_by` counting commits added since the handoff, `behind` with `ahead_by` counting commits the saved revision is ahead of the current `HEAD`, `diverged` when the histories share an ancestor but neither commit contains the other, and `unknown` when the saved commit is missing, invalid, or shares no history with `HEAD` (or Git is unavailable). `saved_commit` and `current_commit` show both sides where readable, and `ahead_by` is null except for `advanced` and `behind`. Handoffs saved before the Git revision section existed report `unknown` with no saved commit. The returned handoff text is never changed, and the agent is instructed to mention drift before asking whether to continue from the saved next steps.

History retention: when you overwrite a named handoff, the previous version is kept as a snapshot. Each overwrite adds one snapshot. Snapshots are removed when the handoff is explicitly removed.

A found `get_context` result also carries `file_changes` for the paths recorded when the handoff was saved, intersecting them with the commit diff from the saved commit to `HEAD` and with current worktree status. Committed modifications and deletions are reported separately, committed and staged renames report both endpoints, and baseline paths that are only dirty in the worktree are `uncertain` (a worktree deletion reports as deleted). Unrelated paths are never flagged. The status is `unknown` with empty lists when the saved baseline is missing or truncated, the saved commit is invalid or unavailable, or Git cannot be read, and `known` when the baseline was `none`. The handoff text is never changed, and the agent is instructed to mention flagged files before asking whether to continue.

An optional `## Links` section may list explicit GitHub issue or pull request URLs (`https://github.com/<owner>/<repo>/issues/<number>` or `.../pull/<number>`, with optional `- ` or `* ` bullets). Links are validated without network fetches and kept in order; malformed entries reject the save before writing, and omitting `## Links` keeps existing behavior.

## Database

The database is `%LOCALAPPDATA%\ContextGuru\contexts.db`. Set `CONTEXTGURU_DB` to use another file. Keep it on a local disk, not a network or synced folder.

Handoffs are stored as plaintext. Never put secrets in one.

```powershell
contextguru --doctor
contextguru doctor --agent claude
```

`--doctor` prints the version, database path, schema version, the project it resolves from the current folder, and a write test. It exits 0 when the schema check and the write test pass, also when the database does not exist yet (the write test is then skipped). It exits 1 if either fails, for example a database that is newer than the tool.

`doctor --agent <agent>` verifies an existing agent registration without modifying configuration. It checks the four marked command files, reads the configured server entry where read-only inspection is available, and probes an isolated MCP `tools/list` handshake using a temporary database. It exits 0 when all four commands are present and marked and the probe either verifies 4 tools or reports `unverified` (for example, an unavailable executable or Grok Build). It exits 1 if a command is missing or unmarked or the registration/probe fails, and exits 2 for invalid arguments.

## License

MIT, see `LICENSE`.
