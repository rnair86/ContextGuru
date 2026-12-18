# Storage

## Overview
Defines synchronous persistence contracts and database health/readiness seams without referencing SQLite. Concrete SQLite implementations (`SqliteContextStore`, `Migrations`, `SqliteStartupMigration`, `SqliteDatabaseDiagnostics`) live in `src/ContextGuru.Infrastructure/Storage/`.

## Interface
- `[IContextStore.cs:IContextStore]`: Synchronous persistence contract defining `Save`, `GetLatest`, `Get`, `List`, and `Remove`.
- `[IStartupMigration.cs:IStartupMigration]`: Readiness seam exposing `Task Completion`.
- `[IDatabaseDiagnostics.cs:IDatabaseDiagnostics]`: Non-mutating database health checks (`CheckSchemaVersion`, `CheckWriteLock`) returning `DatabaseCheckResult`.
- `[StorageExceptions.cs:DatabaseBusyException]`: Exception wrapping SQLite busy/locked errors (codes `5` and `6`).
- `[StorageExceptions.cs:SchemaTooNewException]`: Exception thrown when database `user_version` exceeds the supported schema version.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
