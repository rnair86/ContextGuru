# ContextGuru.Tests

## Overview
xUnit v2 test suite (`ContextGuru.Tests.csproj`, `IsPackable=false`) verifying `ContextGuru.Core` and the `ContextGuru` CLI/MCP server across unit tests, SQLite persistence and locking tests, out-of-process stdio MCP integration tests, diagnostics, and agent installer tests. Test fixtures live in `Expected/` (`Expected/schema-v1.sql` is embedded as `ContextGuru.Tests.Expected.schema-v1.sql`).

## Interface
- Test harness helpers:
  - `[TempDir.cs:TempDir]` — `IDisposable` temporary directory (`cg-<guid>` under `Path.GetTempPath()`) with `Path`, `Sub(string relative)`, and recursive `Dispose()`.
  - `[FixedTimeProvider.cs:FixedTimeProvider]` — deterministic `TimeProvider` with settable `Now` (defaults to `2026-11-21T10:00:00Z`) and `GetUtcNow()`.
  - `[ServerProcess.cs:ExitResult]` — record `(int ExitCode, string Stdout, string Stderr)` returned by process exit waits.
  - `[ServerProcess.cs:ServerProcess]` — `IAsyncDisposable` child-process runner for `dotnet ContextGuru.dll` from `AppContext.BaseDirectory`, providing `Start(...)`, `Transport(...)`, `ReadLineAsync(TimeSpan)`, `WaitForExitAsync(TimeSpan?)`, `WaitUntilExitedAsync(TimeSpan)`, `Kill()`, and `DisposeAsync()`.
  - `[ServerProcess.cs:ServerSession]` — `IAsyncDisposable` pair of `ServerProcess` and `McpClient` (`Client`), providing `StartPairAsync(...)` to launch and connect two concurrent server processes against the same database.
- Test classes:
  - `[ModelsTests.cs:ModelsTests]` — verifies `ProjectSource` enum ordering (`Argument`, `Roots`, `Cwd`) and nullable previous fields on `SaveResult`.
  - `[HandoffTemplateTests.cs:HandoffTemplateTests]` — tests `HandoffTemplate.Validate`, `NextStepsHasContent`, `NormalizeName`, `IsValidName`, and `BadNameMessage`.
  - `[ProjectResolverTests.cs:ProjectResolverTests]` — tests `ProjectResolver.Resolve`, `RootPathsFromUris`, `MakeKey`, `InvalidProjectPathException`, `.git` directory/file walk, home/root warnings, and symlink/junction resolution via `TryLink`.
  - `[MigrationTests.cs:MigrationTests]` — tests `Migrations.Run`, `Migrations.Open`, `Migrations.ReadUserVersion`, WAL enforcement, `SchemaTooNewException`, idempotency, connection settings, and exact schema comparison against `[Expected/schema-v1.sql]` via `ExpectedSchema()`.
  - `[SqliteContextStoreTests.cs:SqliteContextStoreTests]` — tests `SqliteContextStore` CRUD, overwrite metadata, UTC millisecond truncation, auto-naming, `DatabaseBusyException` under write and `PRAGMA locking_mode=EXCLUSIVE` locks, `GetLatest`/`List` tie-breaking (with and without `contexts_latest`), project isolation, and `ResolveDatabasePath`.
  - `[ContextToolsTests.cs:ContextToolsTests]` — directly invokes `ContextTools.SaveContext` to verify pre-cancelled `CancellationToken` handling.
  - `[DoctorTests.cs:DoctorTests]` — tests `Doctor.Run` and `contextguru --doctor` CLI output keys, missing/corrupt/directory/newer-schema/locked databases, `.git` detection, write-test rollback, relative path resolution, and argument validation.
  - `[ServerHostTests.cs:ServerHostTests]` — tests host startup via `ServerProcess`: unknown-argument exit code 2, JSON-RPC-only stdout, log file creation with PID, resilience to newer schema or uncreatable DB folder, and ignoring working-folder `appsettings.json` and `Logging__Console__LogLevel__Default` overrides.
  - `[StdioToolTests.cs:StdioToolTests]` — end-to-end stdio MCP tests (`IAsyncLifetime`) covering `save_context`, `get_context`, `list_contexts`, `remove_context`, tool schemas and annotations (`DestructiveHint`/`ReadOnlyHint`), `<<<HANDOFF {id} BEGIN/END>>>` wrapping, MCP roots and raw JSON-RPC fallback (`RawGetAsync`), log redaction of handoff text, startup migration faults/recovery, and two-process concurrency via `ServerSession.StartPairAsync`.
  - `[TemplateTests.cs:TemplateTests]` — tests `AgentTargets` and `TemplateRenderer` for every agent in `AgentTargets.Names` command/skill templates, managed markers, front matter, and unknown agent/command rejection.
  - `[InstallerTests.cs:InstallerTests]` - tests `Installer` and `AgentTargets` install/uninstall idempotency, `.bak`/`.bak.N` backups, symlink preservation, Windows protected ACL preservation (`Install_ProtectedAcl_IsKept`), `BeforeConfigWrite` TOCTOU aborts, malformed JSON/UTF-8/TOML handling, stubbed `codex.cmd` via `CodexSearchPath`, real `codex` CLI isolated via `CODEX_HOME`, `agents --list` detection evidence/unknown/no-match fixtures (including `claude` and `agy` CLI evidence), and CLI argument routing.
- Subdirectories:
  - `Expected/` — fixture directory containing `schema-v1.sql` (no separate contract file).

## Invariants
- Every test isolates filesystem state inside a `[TempDir.cs:TempDir]` and passes `CONTEXTGURU_DB` or an explicit temp path; tests must never touch real user agent configurations or the default user database (`[InstallerTests.cs:InstallerTests]`, `[ServerProcess.cs:ServerProcess]`).
- All child-process waits (`[ServerProcess.cs:ServerProcess.ReadLineAsync]`, `[ServerProcess.cs:ServerProcess.WaitForExitAsync]`, `[ServerProcess.cs:ServerProcess.WaitUntilExitedAsync]`) and MCP client calls (`[StdioToolTests.cs:StdioToolTests.Timeout]`, `[ServerProcess.cs:ServerSession.ConnectAsync]`) are bounded by timeouts; on timeout or disposal, the entire child process tree is killed so temp directories can be deleted.
- xUnit v2 has no dynamic skip: tests that require symbolic links or junctions (`[ProjectResolverTests.cs:ProjectResolverTests.TryLink]`, `[InstallerTests.cs:InstallerTests.Link]`) fail instead of returning early if link creation fails.
- `[InstallerTests.cs:InstallerTests]` tests that invoke the real `codex` CLI rely on `Installer` setting `CODEX_HOME` to a folder inside `TempDir`, verified by `[InstallerTests.cs:InstallerTests.Codex_Install_RunsInTheCodexHome_WithTheExactArguments]`.
- `[MigrationTests.cs:MigrationTests.Run_NewDatabase_SchemaMatchesExpectedFile]` enforces that the normalized `sqlite_master` output of v1 migrations matches the embedded `Expected/schema-v1.sql` snapshot byte-for-byte.
- `[StdioToolTests.cs:StdioToolTests]` suppresses `MCP9005` because the MCP SDK marks roots obsolete while ContextGuru still tests roots support for Claude Code.

## Side Effects
- Creates and recursively deletes temporary directories under `Path.GetTempPath()` via `[TempDir.cs:TempDir]` (and one transient subfolder under `Environment.CurrentDirectory` in `[InstallerTests.cs:InstallerTests.Codex_RelativePathEntry_IsSkipped]`, cleaned up in `finally`).
- Spawns `dotnet ContextGuru.dll` child processes via `[ServerProcess.cs:ServerProcess]` and `[ServerProcess.cs:ServerSession]` with redirected stdio pipes, creating temporary SQLite files (`.db`, `-wal`, `-shm`) and Serilog log files under each test's `TempDir`.
- Creates file/directory symbolic links or Windows junctions (`cmd /c mklink /J`) in `[ProjectResolverTests.cs:ProjectResolverTests.TryLink]` and `[InstallerTests.cs:InstallerTests.Link]`, and modifies Windows file ACLs and `FileAttributes.ReadOnly` on temporary files in `[InstallerTests.cs:InstallerTests]` (restored in `finally`).
- Spawns stub `codex.cmd` scripts and the real `codex` CLI process (scoped to `TempDir` via `CODEX_HOME`) in `[InstallerTests.cs:InstallerTests]`.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
