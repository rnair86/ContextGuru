CS1 fixed. The parser matches the untrimmed branch prefix, and the detached-HEAD regression test covers the impersonating filename.

CS2 fixed. One ordered, project-scoped SQLite query retrieves suggestion metadata and bodies from a consistent snapshot.

CS4 [Optional][regression] src/ContextGuru.Infrastructure/Storage/SqliteContextStore.cs:132: The query materializes every project handoff body simultaneously. Why: Peak memory grows with the combined size of all saved bodies, even though suggestions retain only branch metadata. Fix: Stream records through a projection that extracts each branch before advancing the reader.

Declined to judge: None.

Mutations:
- `SqliteContextStore.cs:126` Change `id DESC` to `id ASC` in `ListWithBodies`. Its new test uses distinct timestamps and does not exercise tie-breaking.
- `SqliteContextStore.cs:132` Swap `Parse(r.GetString(4))` and `Parse(r.GetString(5))`. The new test does not distinguish creation from update timestamps.
- `SqliteContextStore.cs:132` Replace `r.IsDBNull(3) ? null : r.GetString(3)` with `null`. The new test does not assert source-agent preservation.