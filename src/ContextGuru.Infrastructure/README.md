# ContextGuru.Infrastructure

## Overview
Implements the concrete I/O adapters for `ContextGuru.Core` seams. References only `ContextGuru.Core` and `Microsoft.Data.Sqlite` (no MCP, hosting, or logging packages).

## Contents
- `Storage/`: `Migrations`, `SqliteContextStore` (`IContextStore`), `SqliteStartupMigration` (`IStartupMigration`), and `SqliteDatabaseDiagnostics` (`IDatabaseDiagnostics`).
- `Projects/`: `FileSystemProjectResolver` (`IProjectResolver`), using `ProjectKey.MakeKey` for canonical storage keys.
- `Install/`: `AtomicFileWriter`, `JsonAgentConfigRegistrar` (`ConfigFormat.Json`), `CodexCliConfigRegistrar` (`ConfigFormat.Toml`), and `AgentInstaller`.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
