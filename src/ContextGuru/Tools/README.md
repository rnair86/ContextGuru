# ContextGuru.Tools

## Overview
Thin MCP stdio adapter exposing the four tools (`save_context`, `get_context`, `list_contexts`, `remove_context`) and their snake_case JSON wire-format records. All validation, project resolution, handoff wrapping, migration waiting, and error mapping live in `ContextGuru.Core.Operations.ContextOperations`.

## Interface
- `ContextTools` (`[ContextTools.cs:ContextTools]`): `[McpServerToolType]` taking `ContextOperations` and `ILogger<ContextTools>`.
  - `AgentInstructions`: Forwards `ContextOperations.AgentInstructions`.
  - `SaveContext`, `GetContext`, `ListContexts`, `RemoveContext`: Fetch MCP client roots (with 5-second timeout when `projectPath` is omitted), call `ContextOperations`, log metadata only (never handoff text), and map `OperationOutcome<T>` via `TryGetValue` to `Results.Ok` or `Results.Error`.
- `Results` (`[Results.cs:Results]`): Wire-format JSON records and `Ok`/`Error`/`Timestamp` helpers.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
