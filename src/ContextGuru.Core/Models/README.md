# Models

## Overview
Immutable domain models and enums shared across project resolution, template validation, SQLite persistence, and the MCP tool layer.

## Interface
- `[ContextRecord.cs:ProjectSource]`: Enum (`Argument`, `Roots`, `Cwd`) indicating how a project root was resolved.
- `[ContextRecord.cs:ProjectInfo]`: Sealed record `(Name, Path, Key, Source, Warning)` carrying resolved project identity and an optional scope warning.
- `[ContextRecord.cs:ContextRecord]`: Sealed record `(Name, Summary, Body, SourceAgent, CreatedAt, UpdatedAt)` representing a full stored handoff.
- `[ContextRecord.cs:ContextListItem]`: Sealed record `(Name, Summary, UpdatedAt, SourceAgent)` representing a metadata-only listing entry.
- `[ContextRecord.cs:SaveResult]`: Sealed record `(Name, Overwritten, PreviousUpdatedAt, PreviousSummary)` describing the outcome of a save operation.
- `[ContextRecord.cs:ValidationError]`: Sealed record `(Field, Message)` representing a single handoff template validation error.
- Subdirectories: None.

## Invariants
- All data transfer types are immutable `sealed record` declarations in `ContextGuru.Core.Models` (`[ContextRecord.cs:ProjectInfo]`, `[ContextRecord.cs:ContextRecord]`, `[ContextRecord.cs:ContextListItem]`, `[ContextRecord.cs:SaveResult]`, `[ContextRecord.cs:ValidationError]`).
- `[ContextRecord.cs:ContextListItem]` intentionally omits `Body` so listing operations return metadata only.
- `[ContextRecord.cs:SaveResult]` populates `PreviousUpdatedAt` and `PreviousSummary` when `Overwritten` is `true`, and leaves them `null` on new inserts.
- Contains pure domain types with no MCP, storage, or logging dependencies.

## Side Effects
- None. All types are pure immutable value definitions.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
