ST3 fixed. `ListWithBodies` and `ReadRecord` both use `ReadRecordRow` at `SqliteContextStore.cs:132,192`.

ST4 [Required][regression] tests/ContextGuru.Tests/SqliteContextStoreTests.cs:266: The new tie-break test leaves `contexts_latest` intact, contrary to AGENTS.md:108. Why: The index can mask removal of `id DESC`, allowing the test to pass incorrectly. Fix: Drop the index before calling `ListWithBodies`, following the existing test at lines 156–163.

Declined to judge: None.