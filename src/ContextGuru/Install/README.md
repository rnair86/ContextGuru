# ContextGuru.Install

## Overview
Registers and unregisters the `contextguru` MCP server entry and installs or removes managed command/skill Markdown files for Claude Code, Codex, and Cursor. Embedded Markdown templates under `Templates/` (`get-context.md`, `list-contexts.md`, `remove-context.md`, `save-context.md`) are compiled into the `ContextGuru` assembly as `ContextGuru.Install.Templates.<commandName>.md` manifest resources and rendered per agent target by `TemplateRenderer`.

## Interface
- `ConfigFormat` (`[AgentTargets.cs:ConfigFormat]`): Enum (`Json`, `Toml`) indicating how an agent stores its MCP server configuration.
- `AgentTarget` (`[AgentTargets.cs:AgentTarget]`): Record describing an agent's config path, format, command folder, file extension, argument placeholder, tool name format, marker line, and skill-layout flag (`UsesSkillLayout`).
  - `GetCommandPath(string commandName)` (`[AgentTargets.cs:AgentTarget.GetCommandPath]`): Resolves the installed path (`<CommandFolder>/cg-<name>/SKILL.md` for skill layout, or `<CommandFolder>/cg-<name><FileExtension>`).
  - `IsManagedCommand(string content)` (`[AgentTargets.cs:AgentTarget.IsManagedCommand]`): Returns whether file content starts with `MarkerLine` (after YAML frontmatter when `UsesSkillLayout` is true).
- `AgentTargets` (`[AgentTargets.cs:AgentTargets]`): Static registry of supported agent targets and command names.
  - `CommandNames` (`[AgentTargets.cs:AgentTargets.CommandNames]`): Enumerates `save-context`, `get-context`, `list-contexts`, and `remove-context` from `CommandDefinition.Names` (`[CommandDefinition.cs:CommandDefinition.Names]`).
  - `For(string agent, string baseFolder)` (`[AgentTargets.cs:AgentTargets.For]`): Returns the `AgentTarget` for `"claude"`, `"codex"`, or `"cursor"`, or throws `ArgumentException`.
- `InstallerException` (`[Installer.cs:InstallerException]`): Exception type for expected install/uninstall failures reported by the CLI with exit code `1`.
- `Installer` (`[Installer.cs:Installer]`): Manages MCP config registration and command file installation under `baseFolder`.
  - `Install(string agent)` (`[Installer.cs:Installer.Install]`): Registers the `contextguru` MCP server entry and writes all four rendered command files.
  - `Uninstall(string agent)` (`[Installer.cs:Installer.Uninstall]`): Removes the `contextguru` MCP server entry and deletes only managed command files.
  - `Run(string[] args, string baseFolder, TextWriter output, TextWriter error)` (`[Installer.cs:Installer.Run]`): CLI entry point for `install|uninstall --agent claude|codex|cursor`; returns `0` on success, `2` for invalid arguments, and `1` for `InstallerException`, `IOException`, or `UnauthorizedAccessException`.
- `TemplateRenderer` (`[TemplateRenderer.cs:TemplateRenderer]`): Loads, caches, and renders embedded command templates from `Install/Templates/*.md`.
  - `ReadTemplate(string commandName)` (`[TemplateRenderer.cs:TemplateRenderer.ReadTemplate]`): Reads and caches the embedded resource `ContextGuru.Install.Templates.<commandName>.md`, verifying the managed marker header.
  - `Render(string commandName, AgentTarget target)` (`[TemplateRenderer.cs:TemplateRenderer.Render]`): Substitutes `{{tool}}`, `{{args}}`, and `{{agent}}` placeholders and prepends YAML frontmatter with LF line endings when `target.UsesSkillLayout` is true.
- Internal helpers: `CommandDefinition` (`[CommandDefinition.cs:CommandDefinition]`) maps the four command names to `cg-*` installed names and snake_case MCP tool names; `CodexConfig` (`[CodexConfig.cs:CodexConfig]`) invokes the `codex` CLI (`mcp get`, `mcp add`, `mcp remove`) with `CODEX_HOME` pinned to the target config folder.

## Invariants
- Config validation and updates always execute before command files are written, so a malformed configuration aborts installation without partial command writes (`[Installer.cs:Installer.Install]`, `[Installer.cs:Installer.InstallJsonEntry]`).
- JSON config parsing uses strict UTF-8 decoding (rejecting invalid byte sequences) and disallows duplicate keys; the root and `mcpServers` property (when present) must be JSON objects (`[Installer.cs:Installer.ReadConfig]`, `[Installer.cs:Installer.ParseOptions]`).
- JSON config writes re-check the target file's raw bytes immediately before replacing and throw `InstallerException` if the file changed concurrently (`[Installer.cs:Installer.WriteConfig]`).
- Symlinks on JSON config files and command files are resolved to their final target before reading or replacing so links are not overwritten (`[Installer.cs:Installer.ResolveLink]`).
- Unmanaged existing command files are backed up before overwrite during install (`[Installer.cs:Installer.Install]`) and never deleted during uninstall (`[Installer.cs:Installer.Uninstall]`).
- Every embedded template in `Install/Templates/*.md` must begin with `<!-- contextguru:managed v1 -->`; otherwise `TemplateRenderer.LoadTemplate` throws `InvalidOperationException` (`[TemplateRenderer.cs:TemplateRenderer.LoadTemplate]`, `[AgentTargets.cs:AgentTargets.ManagedMarker]`).
- `CodexConfig.Find` only searches fully qualified `PATH` directories (never the current directory), and `CodexConfig.Run` always sets `CODEX_HOME` to the target config folder while capturing both stdout and stderr (`[CodexConfig.cs:CodexConfig.Find]`, `[CodexConfig.cs:CodexConfig.Run]`).
- `CodexConfig.IsRegistered` rejects unexpected or unparseable JSON from `codex mcp get --json` with `InstallerException` rather than treating it as unregistered (`[CodexConfig.cs:CodexConfig.IsRegistered]`).

## Side Effects
- Creates parent directories and atomically writes or replaces agent MCP configuration files (`.claude.json`, `.cursor/mcp.json`) and command/skill Markdown files under `baseFolder`, creating `.bak` / `.bak.N` backups when replacing existing configs or unmanaged command files (`[Installer.cs:Installer.WriteAtomically]`, `[Installer.cs:Installer.FreeBackupName]`).
- Deletes managed command/skill files on uninstall (`[Installer.cs:Installer.Uninstall]`).
- Spawns the external `codex` CLI process (`codex mcp get|add|remove`) with `CODEX_HOME` set, taking a temporary `.bak` copy of `config.toml` and deleting the backup if the file bytes are unchanged afterwards (`[CodexConfig.cs:CodexConfig.Run]`, `[Installer.cs:Installer.RunWithBackup]`).
- Preserves existing Unix file modes on temp files when replacing existing files on non-Windows platforms (`[Installer.cs:Installer.WriteAtomically]`).
- Caches loaded embedded templates in a process-wide `ConcurrentDictionary` (`[TemplateRenderer.cs:TemplateRenderer.Templates]`).

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
