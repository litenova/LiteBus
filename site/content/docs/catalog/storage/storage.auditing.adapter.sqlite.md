# Auditing SQLite Adapter

- **ID**: `storage.auditing.adapter.sqlite`
- **Package**: `LiteBus.Auditing.Storage.Sqlite` (feature bridge)
- **Shared dependency**: `LiteBus.Storage.Sqlite` (technology adapter)
- **Summary**: A scoped `SqliteAuditTrail<TDocument>` stages audit records in the ambient SQLite transaction, and `SqliteAuditChainStore<TDocument>` implements the chain store port on three SQLite tables.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IAuditTrail` | `WriteAsync` |
| `IAuditChainStore<TDocument>` | `ReadHeadAsync`, `AppendAsync`, `ListUnlinkedAsync`, `ListUnlinkedSegmentsAsync`, `ReadSegmentAsync`, `ListHeadsAsync`, `StoreCheckpointAsync`, `ReadCheckpointAsync`, `ListUnpublishedAsync`, `MarkPublishedAsync`, `ExpireAsync`, `EraseAsync` |
| `ICheckpointSource` | `GetLatestAsync` |

Staging is not part of `IAuditChainStore<TDocument>`: successful records stage through the store audit trail, and contract tests stage through `IStagingAuditChainStore<TDocument>`.

## SQLite Behavior

- Register with `auditing.UseSqliteStore(configure)` inside `AddAuditing`, where the action configures a `SqliteAuditModuleBuilder`:

```csharp
auditing.UseSqliteStore(sqlite => sqlite.UseConnectionString("Data Source=audit.db"));
```

- Calling `UseSqliteStore` twice records the store once and only the first configuration action runs. Registering it after another audit store is already registered fails composition.
- The builder selects the connection with `UseConnectionString(...)`, `UseConnectionFactory(SqliteConnectionFactory)`, `UseConnection(...)`, or `UseConnectionOptions(SqliteConnectionOptions)`, replaces store options with `UseOptions(SqliteAuditStoreOptions)`, toggles append-only triggers with `EnableAppendOnlyTriggers(bool)`, registers schema creation on startup with `EnsureSchemaCreationOnStartup()`, and leaves schema creation to migrations with `DisableSchemaInitialization()`.
- A record for a successful mediation joins the ambient business transaction through `ISqliteTransactionProvider` when the ambient scope matches this store database key, so captured records commit or roll back with the handler change. A record for a denial, failure, cancellation, or invalid message is staged out of band on its own connection and committed immediately.
- The default document is `SqliteAuditRecord`, mapped by `SqliteAuditRecordMapper`, segmented by `SqliteAuditRecordSegmenter` into `{category}/{year}` with `uncategorized` for a record that carries no category, and canonicalized by `SqliteAuditRecordCanonicalizer` unless the chain configuration names its own. An explicit `StoreAs` or `SegmentBy` call on the chain builder always wins over the store defaults, regardless of call order.
- The heads table holds one row per segment with the conditional-write version. Every linked append asserts the expected head version and throws `AuditHeadConflictException` on mismatch, and duplicate sequences are backed by a unique constraint that surfaces the same way.
- Stored checkpoints carry their publish state. The chain store reads them back as the first verification source.

## Schema Versions

- The audit schema uses version 1 (`SqliteAuditSchema.CurrentSchemaVersion`). Its records table holds staged and linked documents, its heads table holds one row per chain segment, and its checkpoints table holds stored checkpoints with their publish state. The tables default to `litebus_audit_records`, `litebus_audit_heads`, and `litebus_audit_checkpoints`.
- The heads table name differs from the EF Core audit adapter; PostgreSQL and SQLite use `litebus_audit_heads` and EF Core uses `litebus_audit_segment_heads`.

## Concurrency Model

- The head version check serializes linked appends per segment inside the SQLite write transaction. A concurrent append fails and the linker retries against the winner, so two records never share a sequence number.
- Unlinked reads return staged documents in commit order, so the linker assigns positions in the order records committed.

## Observability

- The schema probe is `auditing.sqlite.schema` (`SqliteAuditSchemaDiagnosticCheck.CheckName`).

## Test Coverage

### `LiteBus.Storage.IntegrationTests` (`Sqlite/Auditing/`)

- `SqliteAuditChainStoreContractTests` inherits the shared `AuditChainStoreContractTests<SqliteAuditRecord>` suite and covers heads, conditional appends, staging, unlinked reads, segment reads, checkpoints, publish state, erasure, and expiry.
- `SqliteAuditTrailAndWalTests` covers staging in the ambient transaction and WAL concurrency.
- `SqliteAuditingOptionsAndEdgeTests` covers options validation and edge cases.
- `SqliteNestedAuditDeadlockTests` covers nested audit staging without deadlock.

## Related Docs

- [Auditing](../../concepts/auditing.md)
- [storage.auditing.adapter.postgresql](storage.auditing.adapter.postgresql.md)
- [storage.auditing.adapter.efcore](storage.auditing.adapter.efcore.md)
- [storage.sqlite.shared-infra](storage.sqlite.shared-infra.md)
