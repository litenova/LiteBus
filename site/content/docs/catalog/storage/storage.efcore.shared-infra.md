# EF Core Shared Infrastructure

- **ID**: `storage.efcore.shared-infra`
- **Name**: EF Core shared infrastructure
- **Maturity**: GA
- **Summary**: This package holds provider-specific lease SQL, bulk update helpers, and relational model utilities for EF-backed durable stores.

## What It Does

`LiteBus.Storage.EntityFrameworkCore` supplies cross-axis EF primitives: provider detection (`EfCoreStorageProvider`), provider-specific lease SQL (PostgreSQL `FOR UPDATE SKIP LOCKED`, SQL Server, MySQL through Oracle's `MySql.EntityFrameworkCore`; Pomelo is recognized but untested, because it has no release for EF Core 10 or later), serializable SQLite lease transactions, SQLite UTC-tick timestamp mapping, relational table qualification, JSON text normalization, bulk update capability probes, and shared durable store operation helpers. Inbox and outbox EF adapters use these types internally. Applications typically interact through axis-specific model extensions and store options.

## Public Surface

### Consumer Contracts

| Type | Role |
| --- | --- |
| `EfCoreStorageProvider` | Provider detection for PostgreSQL, SQL Server, MySQL, SQLite, and InMemory |
| `EfCoreRelationalLeaseExecutor` | Internal. Executes provider lease SQL against a `DbContext` |
| `EfCorePostgreSqlLeaseSql` / `EfCoreSqlServerLeaseSql` / `EfCoreMySqlLeaseSql` | Internal lease statement templates |
| `EfCoreDurableStoreOperations` | Internal shared state transition helpers |
| `EfCoreBulkUpdateCapabilities` | Internal provider bulk update feature detection |
| `EfCoreRelationalModelColumnTypes` | Payload and trace column type mapping |
| `EfCoreJsonTextNormalizer` | Internal JSON serialization alignment for relational providers |
| `EfCoreProviderResolver` | Resolves the provider from a `DbContext` |

### Invocation

| API | Typical caller |
| --- | --- |
| `EfCoreRelationalLeaseExecutor` | `EfCoreInboxStore` / `EfCoreOutboxStore` lease paths |
| `EfCoreDurableStoreOperations` | Persist, mark failed, dead-letter transitions |
| `EfCoreRelationalModelColumnTypes` | Model configuration extensions |
| `EfCoreProviderResolver` | Store construction and lease SQL selection |

### Registration

- These types are not registered directly. The inbox/outbox EF storage feature bridges consume them.
- Provider detection runs against an operation context created by the application's `IDbContextFactory<TContext>`.

### Configuration

| Option surface | Purpose |
| --- | --- |
| EF provider package | Determines lease SQL and column types (Npgsql, SQL Server, `MySql.EntityFrameworkCore`, or Pomelo once it ships for EF Core 10 or later) |
| Store options `SchemaName` / `TableName` | Must match fluent model configuration |
| Provider hint on model extensions | Selects text storage for payload and provider-specific storage for trace context |

### Extension Points

- Internal lease and persist helpers are shared with the inbox and outbox EF adapters through `InternalsVisibleTo`. Custom adapters build on the public provider resolver, column types, and table qualifier.
- Unsupported providers throw `EfCoreStorageNotSupportedException` at resolve time.

## Packages

| Package | Dependency role |
| --- | --- |
| `LiteBus.Storage.EntityFrameworkCore` | Technology adapter |

## Requires

- An EF Core relational provider package used by the application (`Npgsql.EntityFrameworkCore.PostgreSQL`, SQL Server, `MySql.EntityFrameworkCore`, and so on) built for the EF Core major that matches the target framework (EF Core 10 on `net10.0`, EF Core 11 on `net11.0`).
- An axis EF storage adapter (`LiteBus.Inbox.Storage.EntityFrameworkCore` or `LiteBus.Outbox.Storage.EntityFrameworkCore`)

## Invariants

- Lease SQL requires a supported relational provider. SQLite leasing runs inside a serializable transaction, which serializes claims across store instances through the database write lock.
- MySQL leasing uses `READ COMMITTED`, the axis `IX_LiteBus_*_CreatedAt` index, and direct primary-key updates so concurrent workers claim disjoint ordered batches without range-lock starvation.
- Store options `SchemaName` and `TableName` must match the EF model configuration used in migrations.
- Payload columns map to text so payload protection can return opaque ciphertext. Trace context uses provider-specific JSON types (`jsonb` on PostgreSQL).
- Table qualification escapes provider quote characters per provider (doubled double-quote for PostgreSQL and SQLite, doubled closing bracket for SQL Server, doubled backtick for MySQL) and rejects null characters.
- Tracked renew and release on providers without bulk update support map a lease-generation concurrency conflict to not-updated, matching the guarded bulk update path. Tracked terminal persist saves one row at a time, so one lost race skips only that row.

## Non-Goals

- It does not register a `DbContext` or run migrations.
- It does not replace the raw Npgsql inbox/outbox stores for apps that prefer ADO.NET-only persistence.
- Saga EF storage ships in `LiteBus.Saga.Storage.EntityFrameworkCore` and consumes these helpers through `InternalsVisibleTo`.

## Observability

No dedicated meters in this package. Processor and queue metrics come from axis packages when a processor is enabled.

| Meter | Instrument | Type | When observed | Tags | Storage coupling |
| --- | --- | --- | --- | --- | --- |
| `LiteBus.Inbox` | `litebus.inbox.queue.depth` | Observable gauge | OpenTelemetry scrape | `litebus.inbox.status` | EF inbox store implements diagnostics role |
| `LiteBus.Inbox` | `litebus.inbox.processor.leases_acquired` | Counter | Each processor pass | none | Lease SQL from this package acquires rows |
| `LiteBus.Inbox` | `litebus.inbox.processor.persist_skipped` | Counter | Terminal persist with lost lease | none | `EfCoreDurableStoreOperations` skip path |
| `LiteBus.Inbox` | `litebus.inbox.processor.persist_rejected` | Counter | Competing persist rejected | none | Optimistic lease guard |
| `LiteBus.Outbox` | `litebus.outbox.queue.depth` | Observable gauge | OpenTelemetry scrape | `litebus.outbox.status` | EF outbox store implements diagnostics role |
| `LiteBus.Outbox` | `litebus.outbox.processor.leases_acquired` | Counter | Each processor pass | none | Lease SQL from this package |
| `LiteBus.Outbox` | `litebus.outbox.processor.persist_skipped` | Counter | Terminal persist with lost lease | none | Shared persist helpers |
| `LiteBus.Outbox` | `litebus.outbox.processor.persist_rejected` | Counter | Competing persist rejected | none | Optimistic lease guard |

Instrument names are public constants on `LiteBusInboxTelemetry` and `LiteBusOutboxTelemetry`.

## Related Docs

- [Inbox EF Core storage](../../integrations/inbox-ef-core-storage.md)
- [Outbox EF Core storage](../../integrations/outbox-ef-core-storage.md)

## Test Coverage

### `LiteBus.Storage.UnitTests`

- `EfCoreStorageExceptionTests` proves the provider resolver throws `EfCoreStorageNotSupportedException` for an unknown provider.
- `EfCoreInboxStoreContractTests` and `EfCoreOutboxStoreContractTests` inherit `InboxStoreContractTests` and `OutboxStoreContractTests` against the EF in-memory provider.
- `EfCoreInboxStoreParityTests` and `EfCoreOutboxStoreParityTests` cover tenant-filtered leasing, stale lease reclaim, within-batch deduplication, and skipped persist on lost lease through the shared operation helpers.

### `LiteBus.Storage.IntegrationTests` (`EntityFrameworkCore/`)

- `EfCoreInboxStorePostgreSqlContractTests`, `EfCoreInboxStoreSqlServerContractTests`, `EfCoreOutboxStorePostgreSqlContractTests`, and `EfCoreOutboxStoreSqlServerContractTests` run the full contract suites against PostgreSQL and SQL Server EF stores.
- `EfCoreOutboxStoreConcurrencyTests` proves concurrent persist applies exactly once.

Untested: dedicated unit tests per provider lease SQL template file (coverage is indirect through the contract and integration suites) and SQLite throughput under sustained multi-process writes (provider contracts cover concurrent claims across independent contexts on one file). Out of scope: automatic EF migrations or `EnsureCreated` from shared infrastructure, and replacing the raw Npgsql inbox and outbox stores for ADO-only deployments. Saga EF storage ships in `LiteBus.Saga.Storage.EntityFrameworkCore` and consumes these helpers through `InternalsVisibleTo`.
