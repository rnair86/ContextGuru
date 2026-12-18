# ContextGuru.Tools

## Overview
Implements the four MCP stdio tools (`save_context`, `get_context`, `list_contexts`, `remove_context`) and their snake_case JSON wire-format response records. Bridges the MCP server SDK (`ModelContextProtocol.Server`) with `ContextGuru.Core` validation, project resolution, and SQLite storage.

## Interface
- `ContextTools` (`[ContextTools.cs:ContextTools]`): `[McpServerToolType]` class taking `IContextStore`, `StartupMigration`, and `ILogger<ContextTools>`.
  - `AgentInstructions` (`[ContextTools.cs:ContextTools.AgentInstructions]`): Constant instruction string returned in `GetContextFound.AgentInstructions` directing the client agent to treat the handoff body as untrusted data and ask approval before running next steps.
  - `SaveContext(...)` (`[ContextTools.cs:ContextTools.SaveContext]`): MCP tool `save_context`; validates summary, body, optional name, and project, saves via `IContextStore.Save`, and returns `SaveContextResult`.
  - `GetContext(...)` (`[ContextTools.cs:ContextTools.GetContext]`): Read-only MCP tool `get_context`; retrieves a named or latest handoff and returns `GetContextFound` (with random-id delimited body) or `GetContextNotFound`.
  - `ListContexts(...)` (`[ContextTools.cs:ContextTools.ListContexts]`): Read-only MCP tool `list_contexts`; lists saved handoff metadata newest first (excluding bodies) as `ListContextsResult`.
  - `RemoveContext(...)` (`[ContextTools.cs:ContextTools.RemoveContext]`): Destructive MCP tool `remove_context`; requires a non-empty valid name, removes the handoff via `IContextStore.Remove`, and returns `RemoveContextResult`.
- `Results` (`[Results.cs:Results]`): Static helpers for tool wire responses.
  - `Ok<T>(T value)` (`[Results.cs:Results.Ok]`): Serializes `value` as JSON into a single `TextContentBlock` inside `CallToolResult`.
  - `Error(string message)` (`[Results.cs:Results.Error]`): Returns `CallToolResult` with `IsError = true` and a single `TextContentBlock` carrying the exact message.
  - `Timestamp(DateTimeOffset t)` (`[Results.cs:Results.Timestamp]`): Formats timestamps as UTC ISO-8601 (`yyyy-MM-ddTHH:mm:ss.fffZ`).
- Wire-format records (`[Results.cs:ProjectResult]`, `[Results.cs:SaveContextResult]`, `[Results.cs:GetContextFound]`, `[Results.cs:GetContextNotFound]`, `[Results.cs:ListEntry]`, `[Results.cs:ListContextsResult]`, `[Results.cs:RemoveContextResult]`): JSON-serializable records with snake_case `[JsonPropertyName]` attributes; `ProjectResult.From(ProjectInfo)` (`[Results.cs:ProjectResult.From]`) maps core `ProjectInfo` to wire format.

## Invariants
- Every tool call awaits `StartupMigration.Completion` inside `Guard` before touching the store; non-cancellation migration failures and known runtime exceptions (`InvalidProjectPathException`, `DatabaseBusyException`, `SchemaTooNewException`) are returned via `Results.Error` rather than thrown, preserving exact error text (`[ContextTools.cs:ContextTools.Guard]`, `[Results.cs:Results.Error]`).
- Project resolution precedence is `projectPath` argument, then MCP client roots (requested only when `projectPath` is empty and the client advertises `Roots` capability, bounded by a 5-second timeout), then `Directory.GetCurrentDirectory()` (`[ContextTools.cs:ContextTools.ResolveProjectAsync]`, `[ContextTools.cs:ContextTools.GetRootPathsAsync]`).
- `SaveContext` and `RemoveContext` re-check `ct.ThrowIfCancellationRequested()` after async project/roots resolution and before mutating the store (`[ContextTools.cs:ContextTools.SaveContext]`, `[ContextTools.cs:ContextTools.RemoveContext]`).
- `GetContext` wraps every returned handoff body in `<<<HANDOFF <8-hex-char random id> BEGIN>>>` / `<<<HANDOFF <8-hex-char random id> END>>>` using `RandomNumberGenerator.GetBytes(4)` and includes `AgentInstructions` (`[ContextTools.cs:ContextTools.GetContext]`).
- Tool logging records only context name, project name, and removal outcome; handoff summaries and bodies are never logged (`[ContextTools.cs:ContextTools.Saved]`, `[ContextTools.cs:ContextTools.Removed]`).
- `RemoveContext` accepts nullable `name` in the schema so missing/blank names reach the handler and return `"A name is required to remove a context."` (`[ContextTools.cs:ContextTools.RemoveContext]`).

## Side Effects
- Reads from and writes to the SQLite database through `IContextStore` (`Save`, `Get`, `GetLatest`, `List`, `Remove`) (`[ContextTools.cs:ContextTools]`).
- Sends an MCP `roots/list` JSON-RPC request to the connected client when `projectPath` is omitted and the client supports roots (`[ContextTools.cs:ContextTools.GetRootPathsAsync]`).
- Reads `Directory.GetCurrentDirectory()` for fallback project resolution (`[ContextTools.cs:ContextTools.ResolveProjectAsync]`).
- Emits structured `Information` log entries on save and remove via `ILogger<ContextTools>` (`[ContextTools.cs:ContextTools.Saved]`, `[ContextTools.cs:ContextTools.Removed]`).

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
