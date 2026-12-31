# ContextGuru.Infrastructure

## Overview
Implements the concrete I/O adapters for `ContextGuru.Core` seams. References only `ContextGuru.Core` and `Microsoft.Data.Sqlite` (no MCP, hosting, or logging packages).

## Contents
- `Storage/`: `Migrations`, `SqliteContextStore` (`IContextStore`), `SqliteStartupMigration` (`IStartupMigration`), and `SqliteDatabaseDiagnostics` (`IDatabaseDiagnostics`).
- `Projects/`: `FileSystemProjectResolver` (`IProjectResolver`), using `ProjectKey.MakeKey` for canonical storage keys.
- `Install/`: `AtomicFileWriter`, `JsonAgentConfigRegistrar` (agents `claude`, `cursor`, `antigravity`), `StrictJsonConfig`, the CLI-driven registrars `CodexCliConfigRegistrar` (`codex`), `OpenCodeConfigRegistrar` (`opencode`), `GrokCliConfigRegistrar` (`grok`) and `MuseCliConfigRegistrar` (`muse`), `AgentCli` (shared CLI specs and helpers for registrars that run an agent CLI), and `AgentInstaller` (picks the registrar by agent name and detects locally installed agents from CLI and config evidence).

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
