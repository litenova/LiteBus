# Processing Composite Store

- **ID**: `storage.composite.processing-store`
- **Summary**: This composite role combines lease and state-writer responsibilities for processor loops.

## Interface Methods

| Composite | Extended interfaces | Methods involved |
| --- | --- | --- |
| `IInboxProcessingStore` | `IInboxLeaseStore`, `IInboxStateWriter` | `LeasePendingAsync`, `RenewLeaseAsync`, `ReleaseLeaseAsync`, `PersistAsync` |
| `IOutboxProcessingStore` | `IOutboxLeaseStore`, `IOutboxStateWriter` | `LeasePendingAsync`, `RenewLeaseAsync`, `ReleaseLeaseAsync`, `PersistAsync` |

Acceptance methods (`AddAsync`, `AddBatchAsync`) remain on append interfaces and are not part of processing composites.

## SQL Behavior

- Composite methods execute against the same physical table as append and operations roles.
- The lease path reads due rows and marks the owner plus the expiry.
- The state path updates status and timestamps with lease guard checks.

## Concurrency Model

- Composite usage keeps lease and state transitions in one store implementation, which avoids cross-store race windows.
- On PostgreSQL, adapters use `FOR UPDATE SKIP LOCKED` for disjoint claims. The EF Core SQLite lease instead runs `BEGIN IMMEDIATE`, and native SQLite writes open `BEGIN IMMEDIATE` transactions.
- Persist operations return applied and skipped counts for lost-lease detection.

## Index Interaction

- Claim operations require the lease scan index.
- Idempotency and topic indexes are not directly used by processing methods but remain part of the same table definition.

## Observability

- Composite operations drive processor metrics:
  - `litebus.inbox.processor.leases_acquired` and `litebus.outbox.processor.leases_acquired`
  - `litebus.inbox.processor.lease_lost` and `litebus.outbox.processor.lease_lost`
  - `litebus.inbox.processor.persist_skipped`, `litebus.inbox.processor.persist_rejected`, `litebus.outbox.processor.persist_skipped`, and `litebus.outbox.processor.persist_rejected`
- The `succeeded`, `published`, `failed`, and `dead_lettered` counters are internal processor counters with no tags.
- Queue-depth gauges reflect status movement across pending, processing/publishing, and terminal states.

## Test Coverage

### `LiteBus.Storage.IntegrationTests` (`PostgreSql/`)

- `PostgreSqlInboxEndToEndTests` and `PostgreSqlOutboxEndToEndTests` cover the lease plus persist path.
- `PostgreSqlInboxProcessorLeaseStressTests` covers concurrent processor claims and a single terminal outcome.
- In `PostgreSqlModuleRegistrationTests`, role interfaces resolve to one singleton store instance.

### `LiteBus.Storage.UnitTests`

- Module dependency tests validate that storage cannot build without its parent durable module.
- EF and InMemory module tests in the same project verify one-instance role mapping per axis adapter.

## Related Docs

- [Architecture](../../architecture/README.md#composite-store-roles)
- [storage.role.lease](storage.role.lease.md)
- [storage.role.state-writer](storage.role.state-writer.md)
