# ContextGuru

## Overview
Thin console host and `dotnet tool` (`contextguru`, packaged via `ContextGuru.csproj`) that dispatches CLI subcommands (`--doctor`, `install`, `uninstall`, `agents --list`) or runs the MCP stdio server. Contains no direct SQLite references.

## Interface
- CLI entry point (`[Program.cs:Top-level statements]`):
  - `contextguru --doctor`: Resolves database path from `CONTEXTGURU_DB` (or default) and runs `Doctor.Run`.
  - `contextguru install|uninstall --agent claude|codex|cursor|antigravity|opencode|grok|muse`: Delegates to `Installer.Run` against `Environment.SpecialFolder.UserProfile`.
  - `contextguru agents --list`: Delegates to `Installer.Run` for a read-only local agent detection report using the user profile and `PATH`.
  - `contextguru` (no arguments): Starts the MCP stdio host registering `ContextTools`, `IProjectResolver`, `IContextStore`, `IStartupMigration`, and `ContextOperations`.
  - Any other arguments write usage to `Console.Error` and return exit code `2`.
- `Doctor` (`[Doctor.cs:Doctor]`): Formats `DiagnosticsReport` from `ContextGuru.Core.Operations.DiagnosticsRunner` into the 8-line `--doctor` output and returns `0` if healthy, `1` otherwise.
- Child directories:
  - [`./Install/README.md`](./Install/README.md) - Thin CLI runner delegating to `AgentInstaller`.
  - [`./Tools/README.md`](./Tools/README.md) - Thin MCP stdio tool adapter and JSON wire-format results.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
