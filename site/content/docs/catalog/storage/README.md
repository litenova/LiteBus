# Storage

This section is a contributor reference for the storage packages that give inbox, outbox, and auditing flows durable persistence. If you build applications on LiteBus, start with [the documentation overview](../../index.md).

Technology-adapter packages hold the shared PostgreSQL, SQLite, and EF Core primitives, and feature bridges implement the storage roles for each durable axis.

## Axis Role

- **Technology adapters**: shared storage infrastructure (`LiteBus.Storage.PostgreSql`, `LiteBus.Storage.Sqlite`, plus EF Core shared utilities in `storage.efcore.shared-infra` and the EF Core SQLite unit of work in `storage.efcore.sqlite-unit-of-work`).
- **Feature bridges**: axis adapters (`LiteBus.Inbox.Storage.*`, `LiteBus.Outbox.Storage.*`, `LiteBus.Auditing.Storage.*`).
- **Primary responsibility**: accept and enqueue writes, processor leasing, state transitions, dead-letter replay, retention cleanup, diagnostics counts, and schema lifecycle for PostgreSQL adapters.

## Store Role Taxonomy

| Role | Inbox interface | Outbox interface | Main behavior |
| --- | --- | --- | --- |
| Append | `IInboxStore` | `IOutboxStore` | Insert pending rows with idempotency handling |
| Lease | `IInboxLeaseStore` | `IOutboxLeaseStore` | Claim due rows for one processor pass |
| Targeted lease | (none) | `IOutboxTargetedLeaseStore` | `LeaseByIdAsync` and `ReleaseByIdAsync` for specific outbox messages in immediate dispatch |
| State writer | `IInboxStateWriter` | `IOutboxStateWriter` | Persist completed, failed, or dead-letter outcomes |
| Dead letter | `IInboxDeadLetterStore` | `IOutboxDeadLetterStore` | Requeue dead-letter rows |
| Retention | `IInboxRetentionStore` | `IOutboxRetentionStore` | Delete terminal rows older than a cutoff |
| Diagnostics | `IInboxDiagnosticsStore` | `IOutboxDiagnosticsStore` | Status counts and schema info |
| Processing composite | `IInboxProcessingStore` | `IOutboxProcessingStore` | Lease plus state writer |
| Operations composite | `IInboxOperationsStore` | `IOutboxOperationsStore` | Dead letter, retention, diagnostics, query, purge |
| Transactional append | `ITransactionalInboxStore` | `ITransactionalOutboxStore` | Append inside caller transaction boundary |

## Package Table

| Package | Dependency role | Role in storage axis |
| --- | --- | --- |
| `LiteBus.Storage.PostgreSql` | Technology adapter | Shared SQL utilities, schema lock/version helpers, work signal, ambient transaction provider contract, shared defaults, holds provider, constraint refusal classifier |
| `LiteBus.Storage.Sqlite` | Technology adapter | Shared SQLite connection factory, schema lifecycle, ambient transaction, work signal, shared defaults, constraint refusal classifier |
| `LiteBus.Storage.EntityFrameworkCore` | Technology adapter | Shared EF Core lease SQL, model column types, durable store operation helpers |
| `LiteBus.Storage.EntityFrameworkCore.Sqlite` | Technology adapter | EF Core SQLite unit of work that commits EF Core and native SQLite writes together |
| `LiteBus.Inbox.Storage.PostgreSql` | Feature bridge | PostgreSQL inbox adapter, schema scripts, transactional inbox participant |
| `LiteBus.Outbox.Storage.PostgreSql` | Feature bridge | PostgreSQL outbox adapter, schema scripts, transactional outbox participant |
| `LiteBus.Outbox.Storage.Marten` | Feature bridge | Marten queued transactional outbox writer on the PostgreSQL outbox table |
| `LiteBus.Commands.Recurring.Storage.PostgreSql` | Feature bridge | Renewable PostgreSQL single-flight lease rows and occurrence store for recurring commands |
| `LiteBus.Auditing.Storage.Marten` | Feature bridge | Marten audit trail, documents, chain store adapter |
| `LiteBus.Auditing.Storage.PostgreSql` | Feature bridge | Npgsql audit tables, chain store adapter, schema |
| `LiteBus.Auditing.Storage.EntityFrameworkCore` | Feature bridge | EF Core entities, model configuration, chain store adapter |
| `LiteBus.Inbox.Storage.EntityFrameworkCore` | Feature bridge | EF Core inbox adapter for all inbox store roles |
| `LiteBus.Outbox.Storage.EntityFrameworkCore` | Feature bridge | EF Core outbox adapter for all outbox store roles |
| `LiteBus.Inbox.Storage.InMemory` | Feature bridge | In-memory inbox adapter for tests and samples |
| `LiteBus.Outbox.Storage.InMemory` | Feature bridge | In-memory outbox adapter for tests and samples |
| `LiteBus.Inbox.Storage.Sqlite` | Feature bridge | Native SQLite inbox adapter and transactional participant |
| `LiteBus.Outbox.Storage.Sqlite` | Feature bridge | Native SQLite outbox adapter and transactional participant |
| `LiteBus.Auditing.Storage.Sqlite` | Feature bridge | Native SQLite audit tables, trail, chain store adapter |
| `LiteBus.Commands.Storage.Sqlite` | Feature bridge | Native SQLite command unit of work and idempotency store |
| `LiteBus.Commands.Storage.EntityFrameworkCore` | Feature bridge | EF Core command unit of work and idempotency store |
| `LiteBus.Commands.Recurring.Storage.Sqlite` | Feature bridge | Native SQLite recurring lease and occurrence store |
| `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore` | Feature bridge | EF Core recurring lease and occurrence store |
| `LiteBus.Commands.Storage.PostgreSql` | Feature bridge | PostgreSQL command idempotency store |
| `LiteBus.Commands.Storage.Marten` | Feature bridge | Marten command unit of work, idempotency store, tenant session factory |
| `LiteBus.Projections.Storage.EntityFrameworkCore` | Feature bridge | EF Core projection processed-event store |
| `LiteBus.Projections.Storage.Marten` | Feature bridge | Marten projection store |

## Capability Index

| Capability | Focus |
| --- | --- |
| [storage.inbox.adapter.postgresql](storage.inbox.adapter.postgresql.md) | Full PostgreSQL inbox adapter surface |
| [storage.outbox.adapter.postgresql](storage.outbox.adapter.postgresql.md) | Full PostgreSQL outbox adapter surface |
| [storage.outbox.adapter.marten](storage.outbox.adapter.marten.md) | Marten queued transactional outbox writer |
| [storage.commands.adapter.postgresql](storage.commands.adapter.postgresql.md) | PostgreSQL command idempotency store |
| [storage.commands.adapter.marten](storage.commands.adapter.marten.md) | Marten unit of work, command idempotency store, and audit trail |
| [storage.commands.recurring.postgresql](storage.commands.recurring.postgresql.md) | PostgreSQL recurring command single-flight lease |
| [storage.postgresql.shared-infra](storage.postgresql.shared-infra.md) | Shared PostgreSQL technology primitives |
| [storage.postgresql.schema-management](storage.postgresql.schema-management.md) | Ensure, validate, and drift checks |
| [storage.postgresql.work-signal](storage.postgresql.work-signal.md) | LISTEN/NOTIFY wake-up path |
| [storage.inbox.adapter.efcore](storage.inbox.adapter.efcore.md) | EF Core inbox adapter surface |
| [storage.outbox.adapter.efcore](storage.outbox.adapter.efcore.md) | EF Core outbox adapter surface |
| [storage.auditing.adapter.marten](storage.auditing.adapter.marten.md) | Marten audit trail and chain store surface |
| [storage.auditing.adapter.postgresql](storage.auditing.adapter.postgresql.md) | PostgreSQL audit trail and chain store surface |
| [storage.auditing.adapter.efcore](storage.auditing.adapter.efcore.md) | EF Core audit trail and chain store surface |
| [storage.inbox.adapter.inmemory](storage.inbox.adapter.inmemory.md) | InMemory inbox adapter surface |
| [storage.inbox.adapter.sqlite](storage.inbox.adapter.sqlite.md) | Native SQLite inbox adapter surface |
| [storage.outbox.adapter.sqlite](storage.outbox.adapter.sqlite.md) | Native SQLite outbox adapter surface |
| [storage.auditing.adapter.sqlite](storage.auditing.adapter.sqlite.md) | Native SQLite audit trail and chain store surface |
| [storage.sqlite.shared-infra](storage.sqlite.shared-infra.md) | Shared SQLite technology primitives, defaults, and work signal |
| [storage.commands.adapter.sqlite](storage.commands.adapter.sqlite.md) | Native SQLite command unit of work and idempotency store |
| [storage.commands.adapter.efcore](storage.commands.adapter.efcore.md) | EF Core command unit of work and idempotency store |
| [storage.commands.recurring.sqlite](storage.commands.recurring.sqlite.md) | Native SQLite recurring lease and occurrence store |
| [storage.commands.recurring.efcore](storage.commands.recurring.efcore.md) | EF Core recurring lease and occurrence store |
| [storage.efcore.sqlite-unit-of-work](storage.efcore.sqlite-unit-of-work.md) | EF Core SQLite unit of work for combined EF Core and native SQLite writes |
| [storage.projections.adapter](storage.projections.adapter.md) | EF Core and Marten projection storage adapters |
| [storage.outbox.adapter.inmemory](storage.outbox.adapter.inmemory.md) | InMemory outbox adapter surface |
| [storage.efcore.shared-infra](storage.efcore.shared-infra.md) | Shared EF Core lease, model, and operation helpers |
| [storage.efcore.schema-ownership](storage.efcore.schema-ownership.md) | Application-owned EF migrations and model configuration |
| [storage.composite.processing-store](storage.composite.processing-store.md) | Composite lease/state role contracts |
| [storage.composite.operations-store](storage.composite.operations-store.md) | Dead-letter, retention, diagnostics, query, and purge composite roles |
| [storage.role.append](storage.role.append.md) | Append semantics and idempotency |
| [storage.role.lease](storage.role.lease.md) | Lease claim semantics and concurrency |
| [storage.role.state-writer](storage.role.state-writer.md) | Terminal state persistence |
| [storage.role.dead-letter](storage.role.dead-letter.md) | Manual replay path |
| [storage.role.retention](storage.role.retention.md) | Retention cutoff and deletes |
| [storage.role.diagnostics](storage.role.diagnostics.md) | Status counts and schema metadata for operators and probes |
| [storage.role.query-purge](storage.role.query-purge.md) | Filtered message queries and destructive purge |
| [storage.transactional.writes](storage.transactional.writes.md) | Transaction-scoped inbox/outbox writes |

## Test Projects

- `LiteBus.Storage.UnitTests`
  - Covers role contracts, PostgreSQL utilities, transactional participant behavior, and module dependency validation.
- `LiteBus.Storage.IntegrationTests`
  - Covers the `PostgreSql/` suite: inbox/outbox store contracts, schema scripts, schema drift, work signal, end-to-end processor behavior, and transactional write integration.
  - Covers the `Sqlite/` suite: native SQLite inbox, outbox, auditing, commands, and recurring store contracts, WAL concurrency, and schema probes, plus the EF Core SQLite unit of work.

## Related Main Documentation

These topics are also covered in the main documentation:

- [Inbox EntityFrameworkCore Storage](../../integrations/inbox-ef-core-storage.md)
- [Outbox EntityFrameworkCore Storage](../../integrations/outbox-ef-core-storage.md)
- [Reliable Messaging](../../reliable-messaging/README.md)
- [Architecture](../../architecture/README.md#storage-axis)
