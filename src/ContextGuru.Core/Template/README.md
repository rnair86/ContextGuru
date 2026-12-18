# Template

## Overview
Validates handoff summaries, markdown bodies, required section headings, next-steps content, and context names against ContextGuru's template rules.

## Interface
- `[HandoffTemplate.cs:HandoffTemplate.MaxSummaryLength]`: Constant `200` (maximum trimmed summary length).
- `[HandoffTemplate.cs:HandoffTemplate.MaxBodyLength]`: Constant `20_000` (maximum trimmed body length).
- `[HandoffTemplate.cs:HandoffTemplate.Validate]`: Validates `(summary, body)` and returns all `ValidationError` items found.
- `[HandoffTemplate.cs:HandoffTemplate.NextStepsHasContent]`: Returns `true` when the `## Next steps` section exists and contains non-placeholder text.
- `[HandoffTemplate.cs:HandoffTemplate.NormalizeName]`: Trims and lowercases a context name (`ToLowerInvariant()`).
- `[HandoffTemplate.cs:HandoffTemplate.IsValidName]`: Checks whether a name matches `^[a-z0-9][a-z0-9_-]{0,63}$`.
- `[HandoffTemplate.cs:HandoffTemplate.BadNameMessage]`: Formats the standard user-facing error message for an invalid context name.
- Subdirectories: None.

## Invariants
- `[HandoffTemplate.cs:HandoffTemplate.Validate]` rejects empty trimmed summaries, raw summaries containing `\n` or `\r`, and trimmed summaries exceeding `MaxSummaryLength` (200). Single-line and max-length errors are both reported when both apply.
- `[HandoffTemplate.cs:HandoffTemplate.Validate]` rejects empty trimmed bodies and trimmed bodies exceeding `MaxBodyLength` (20,000).
- Required level-2 headings (`## Goal`, `## Done`, `## Decisions`, `## Open tasks`, `## Next steps`, matched case-insensitively) must each appear exactly once and in that exact order (`[HandoffTemplate.cs:HandoffTemplate.Validate]`). Out-of-order checks cover both first occurrences and repeated headings that reappear after later headings.
- Heading detection ignores lines inside `` ``` `` and `~~~` code fences; an unclosed fence hides the remainder of the body (`[HandoffTemplate.cs:HandoffTemplate.ParseHeadings]`).
- `[HandoffTemplate.cs:HandoffTemplate.NextStepsHasContent]` slices from `## Next steps` to the next level-2 heading (or end of body) and treats trimmed text matching `^[-*]?\s*(n/a|none)\.?$` (case-insensitive) as empty placeholder content.
- Valid names must start with `[a-z0-9]`, use only `[a-z0-9_-]`, and be 1 to 64 characters long (`[HandoffTemplate.cs:HandoffTemplate.IsValidName]`).

## Side Effects
- None. All operations are pure string validation and regex matching using source-generated `Regex`.

## Verification
- Run: `dotnet test ContextGuru.slnx -c Release`
