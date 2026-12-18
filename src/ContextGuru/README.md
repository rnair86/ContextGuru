# ContextGuru

## Overview
Executable console host and `dotnet tool` (`contextguru`, packaged via `ContextGuru.csproj`) that dispatches CLI subcommands (`--doctor`, `install`, `uninstall`) or runs the MCP stdio server. Coordinates background schema migration (`StartupMigration`), non-mutating diagnostics (`Doctor`), logging configuration, and DI wiring for `ContextGuru.Tools` and `ContextGuru.Core`.

## Interface
- CLI entry point (`[Program.cs:Top-level statements]`):
  - `contextguru --doctor`: Resolves database path from `CONTEXTGURU_DB` (or default) and runs `Doctor.Run`.
  - `contextguru install|uninstall --agent claude|codex|cursor`: Delegates to `Installer.Run` against `Environment.SpecialFolder.UserProfile`.
  - `contextguru` (no arguments): Starts the MCP stdio host registering `ContextTools`, `IContextStore` (`SqliteContextStore`), and `StartupMigration`.
  - Any other arguments write usage to `Console.Error` and return exit code `2`.
- `Doctor` (`[Doctor.cs:Doctor]`):
  - `Run(string dbPath, string workingFolder, TextWriter output)` (`[Doctor.cs:Doctor.Run]`): Prints version, database path, schema version status, resolved project details, `.git` presence, and write-lock check result; returns `0` if schema and write checks pass, `1` otherwise.
- `StartupMigration` (`[StartupMigration.cs:StartupMigration]`):
  - `StartupMigration(string dbPath)` (`[StartupMigration.cs:StartupMigration]`): Starts `Migrations.Run(dbPath)` on a background task, mapping SQLite busy/locked errors (codes 5 and 6) to `DatabaseBusyException`.
  - `StartupMigration(Exception failure)` (`[StartupMigration.cs:StartupMigration]`): Creates an already-faulted migration for pre-migration startup errors (such as an uncreatable database directory).
  - `Completion` (`[StartupMigration.cs:StartupMigration.Completion]`): Returns the migration task; if the previous attempt faulted with `DatabaseBusyException`, retries `Migrations.Run` under a `Lock`.
- Child components:
  - [`./Install/README.md`](./Install/README.md) - Agent MCP configuration registration and embedded command/skill template rendering (`ContextGuru.Install`).
  - [`./Tools/README.md`](./Tools/README.md) - MCP stdio tool handlers and JSON wire-format results (`ContextGuru.Tools`).

## Invariants
- In MCP server mode, stdout is strictly reserved for the MCP stdio protocol; console logging is routed exclusively to stderr (`LogToStandardErrorThreshold = LogLevel.Trace`) (`[Program.cs:ConfigureLogging]`).
- The host is built with `Host.CreateEmptyApplicationBuilder` (no default configuration sources) so workspace `appsettings.json` files or logging environment variables cannot alter server behavior or log levels (`[Program.cs:Top-level statements]`).
- Startup path-resolution or migration failures (including newer database schemas) never crash the MCP server at startup; they fault `StartupMigration.Completion` and are logged as errors while tools surface them on invocation (`[Program.cs:Top-level statements]`, `[StartupMigration.cs:StartupMigration]`).
- `Doctor.Run` is non-mutating: if the database file does not exist it skips the write check and does not create the file; if it exists it opens read-write, begins an immediate transaction, and immediately rolls it back (`[Doctor.cs:Doctor.CheckSchemaVersion]`, `[Doctor.cs:Doctor.CheckWriteLock]`).
- `StartupMigration.Completion` retries transient `DatabaseBusyException` faults on subsequent accesses while preserving non-busy faults (`[StartupMigration.cs:StartupMigration.Completion]`).

## Side Effects
- Reads the `CONTEXTGURU_DB` environment variable and `Directory.GetCurrentDirectory()` (`[Program.cs:Top-level statements]`).
- In server mode, creates the database directory (via `SqliteContextStore.ResolveDatabasePath`), runs SQLite schema migrations on a background thread (`Migrations.Run`), and writes daily rolling shared log files (`<dbDir>/logs/contextguru-.log`, 7-day retention, no file size cap) via Serilog (`[Program.cs:ConfigureLogging]`, `[StartupMigration.cs:StartupMigration.Start]`).
- In `--doctor` mode, opens an existing SQLite database in `ReadWrite` mode to read `PRAGMA user_version` and acquire/roll back a `BEGIN IMMEDIATE` write lock, writing diagnostic lines to `output` (`[Doctor.cs:Doctor.Run]`).
- In `install`/`uninstall` mode, delegates to `ContextGuru.Install.Installer.Run`, which mutates agent config and command files under the user profile directory (`[Program.cs:Top-level statements]`).

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
