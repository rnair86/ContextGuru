# Storage

## Overview
Provides synchronous SQLite persistence for handoff contexts, schema migrations tracked via `PRAGMA user_version`, database path resolution with Unix permission hardening, and typed concurrency/schema exceptions.

## Interface
- `[IContextStore.cs:IContextStore]`: Synchronous persistence contract defining `Save`, `GetLatest`, `Get`, `List`, and `Remove`.
- `[Migrations.cs:Migrations]`: Schema migration runner and connection factory exposing `Latest`, `Open`, `Run`, and `ReadUserVersion`.
- `[SqliteContextStore.cs:SqliteContextStore]`: `IContextStore` implementation backed by SQLite, also exposing static `GetDatabasePath` and `ResolveDatabasePath`.
- `[StorageExceptions.cs:DatabaseBusyException]`: Exception wrapping SQLite busy/locked errors (codes `5` and `6`).
- `[StorageExceptions.cs:SchemaTooNewException]`: Exception thrown when database `user_version` exceeds `Migrations.Latest`, exposing `Found` and `Supported`.
- Subdirectories: None.

## Invariants
- `[IContextStore.cs:IContextStore]` is synchronous; `[SqliteContextStore.cs:SqliteContextStore]` does not run migrations automatically, so callers must invoke `[Migrations.cs:Migrations.Run]` first.
- Every connection opened via `[Migrations.cs:Migrations.Open]` uses `Pooling = false`, `DefaultTimeout = 5`, and executes `PRAGMA busy_timeout=5000` on open.
- `[Migrations.cs:Migrations.Run]` enables `PRAGMA journal_mode=WAL` when `user_version == 0` and throws `InvalidOperationException` if WAL is not activated (database must reside on a local disk). If `user_version > Latest`, `[StorageExceptions.cs:SchemaTooNewException]` is thrown.
- Schema v1 defines `contexts` with `UNIQUE(project_key, name)` and index `contexts_latest` on `(project_key, updated_at DESC, id DESC)` (`[Migrations.cs:Migrations.Steps]`). `[SqliteContextStore.cs:SqliteContextStore.GetLatest]` and `[SqliteContextStore.cs:SqliteContextStore.List]` order by `updated_at DESC, id DESC`.
- Timestamps are sourced from `TimeProvider.GetUtcNow()` and serialized in UTC as `yyyy-MM-ddTHH:mm:ss.fff'Z'` (`[SqliteContextStore.cs:SqliteContextStore]`).
- Overwriting an existing `(project_key, name)` in `[SqliteContextStore.cs:SqliteContextStore.Save]` updates `summary`, `body`, `source_agent`, and `updated_at` in place while preserving `id` and `created_at`.
- When `name` is `null` in `[SqliteContextStore.cs:SqliteContextStore.Save]`, `[SqliteContextStore.cs:SqliteContextStore.FirstFreeAutoName]` generates `yyyyMMdd-HHmmss` (UTC), appending `-2`, `-3`, etc. until free for that `project_key`.
- All write operations run inside a single `BeginTransaction()` (`BEGIN IMMEDIATE`) (`[SqliteContextStore.cs:SqliteContextStore.ExecuteWrite]`, `[Migrations.cs:Migrations.Run]`).
- SQLite error codes `5` (`SQLITE_BUSY`) and `6` (`SQLITE_LOCKED`) in `[SqliteContextStore.cs:SqliteContextStore.ExecuteRead]` are mapped to `[StorageExceptions.cs:DatabaseBusyException]`.
- `[SqliteContextStore.cs:SqliteContextStore.GetDatabasePath]` is read-only and falls back to `LocalApplicationData/ContextGuru/contexts.db` when `envOverride` is null or empty.

## Side Effects
- `[SqliteContextStore.cs:SqliteContextStore.ResolveDatabasePath]` creates the parent directory (mode `0700` on Unix) and, on Unix, creates an empty database file with mode `0600` if it does not exist.
- `[Migrations.cs:Migrations.Open]`, `[Migrations.cs:Migrations.Run]`, and `[SqliteContextStore.cs:SqliteContextStore]` open SQLite connections, create/modify the database and WAL files on disk, execute SQL statements, and acquire write locks via `BEGIN IMMEDIATE`.
- Reads `Environment.SpecialFolder.LocalApplicationData` and `OperatingSystem.IsWindows()` (`[SqliteContextStore.cs:SqliteContextStore.GetDatabasePath]`, `[SqliteContextStore.cs:SqliteContextStore.ResolveDatabasePath]`).

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
