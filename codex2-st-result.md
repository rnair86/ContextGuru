ST1 fixed. Suggestions use one bulk store query, with ranking retained in `ContextOperations`.

ST2 fixed. `ReadBranch` is abstract and explicitly implemented by the test fake.

ST3 [Optional][regression] src/ContextGuru.Infrastructure/Storage/SqliteContextStore.cs:132: Duplicated Code. `ListWithBodies` repeats the six-column record mapping in `ReadRecord` at line 193. Why: Future column or parsing changes can leave the two readers inconsistent. Fix: Extract a shared `SqliteDataReader` row-mapping helper and call it from both methods.

Declined to judge: None.