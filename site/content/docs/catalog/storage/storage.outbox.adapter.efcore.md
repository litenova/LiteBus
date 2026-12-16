# Outbox Entity Framework Core Adapter

- **ID**: `storage.outbox.adapter.efcore`
- **Package**: `LiteBus.Outbox.Storage.EntityFrameworkCore` (feature bridge)
- **Shared dependency**: `LiteBus.Storage.EntityFrameworkCore` (technology adapter)
- **Summary**: A single `EfCoreOutboxStore` instance implements all outbox store roles on `DbSet<OutboxMessageEntity>` through Entity Framework Core, using factory-created operation contexts and provider-specific leasing for PostgreSQL, SQL Server, MySQL, SQLite, and in-memory EF providers.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IOutboxStore` | `AddAsync`, `AddBatchAsync` |
| `IOutboxLeaseStore` | `LeasePendingAsync`, `RenewLeaseAsync`, `ReleaseLeaseAsync` (via `ILeaseRenewable`) |
| `IOutboxTargetedLeaseStore` | `LeaseByIdAsync`, `ReleaseByIdAsync` |
| `IOutboxStateWriter` | `PersistAsync` |
| `IOutboxDeadLetterStore` | `RequeueAsync` |
| `IOutboxRetentionStore` | `DeletePublishedOlderThanAsync` |
| `IOutboxDiagnosticsStore` | `GetStatusCountsAsync`, `GetSchemaInfoAsync` |
| `IOutboxMessageQuery` and `IOutboxPurgeStore` | `QueryAsync`, `PurgeAsync` |
| `ITransactionalOutbox<TContext>` | `EnqueueAsync` on the caller `DbContext` |

`IOutboxTargetedLeaseStore` is a separate interface from `IOutboxLeaseStore`, so third-party stores keep compiling without it. `EnableImmediateDispatch` requires it and fails at composition with `LiteBusConfigurationException` when the registered store does not implement it.

## Entity Framework Core Behavior

- Register with `outbox.UseEntityFrameworkCoreStorage(o => o.UseDbContext<AppDbContext>())` inside `AddOutbox`, where `AppDbContext` implements `IOutboxDbContext`.

```csharp
outbox.UseEntityFrameworkCoreStorage(o =>
{
    o.UseDbContext<AppDbContext>();
    o.EnableSaveChangesInterceptor();
});
```

- Default auto-commit operations create and dispose a context through `IDbContextFactory<TContext>`. `IOutboxStore.AddAsync` is the auto-commit store call (it calls `SaveChanges`); `EnqueueAsync` is declared on `ITransactionalOutbox<TContext>` and the `IOutbox` facade, not on the store role. For caller-owned transactional patterns, see [storage.transactional.writes](storage.transactional.writes.md).
- `HarvestEfCoreDomainEvents<TContext>()` on `OutboxModuleBuilder` configures the context, enables the interceptor, and registers the domain event harvester in one call. On the storage builder, `HarvestDomainEvents()` registers the harvester only.
- `EntityFrameworkCoreOutboxStoreOptions` sets schema, table, and lease provider override. `EnableSaveChangesInterceptor()` and `EnforceTransactionalSetup()` enable the transactional enqueue path; the interceptor must also be registered on `DbContextOptions`. `GetModelBuilderConfiguration()` configures the application-owned EF model (see [storage.efcore.schema-ownership](storage.efcore.schema-ownership.md)).
- The store supports PostgreSQL, SQL Server, MySQL, SQLite, and in-memory EF providers for leasing. MySQL uses a chronological index with skip-locked `READ COMMITTED` transactions. SQLite uses UTC-tick timestamp columns and serializable file transactions.
- `OutboxMessageEntity.Handler` maps to the nullable `handler` column, so the EF model carries the per-handler delivery target the same way the PostgreSQL version 2 shape does. Leased, queried, and purged envelopes carry the recorded handler full name.
- Targeted lease (`LeaseByIdAsync`, request `OutboxTargetedLeaseRequest`) claims only the listed messages that are `Pending`, `Failed`, or `Publishing` with an expired lease, regardless of `VisibleAfter`, with the same side effects as `LeasePendingAsync` (owner, expiry, attempt count, lease generation). Messages it cannot claim are skipped and not returned, and an empty identifier list returns an empty result. Relational providers claim with one guarded update per identifier, so no caller-sized identifier list reaches the database; identifier-list queries consult `EfCoreCollectionParameters`, which sends the list as a single collection parameter on SQL Server.
- Targeted release (`ReleaseByIdAsync`, request `OutboxTargetedReleaseRequest`) returns one leased message to the processor, fenced by owner and lease generation: it sets `VisibleAfter`, decrements the attempt count, and returns the message to pending (or failed when it already carries an error).
- Schema and table names in options must match `OnModelCreating` configuration. A null filter or lease tenant means no tenant restriction; an empty string matches only unscoped rows.
- Strict batches pre-check known duplicates and throw `IdempotencyConflictException` for conflicting content. Only concurrent races reach the database unique index. Single-add strict checks apply to rows staged on the same context as well. After a unique violation, the store reinserts rows that are still missing, and chains the database error when the retry also fails.
- `EnableSaveChangesInterceptor()` registers both `ITransactionalOutbox<TContext>` and the non-generic `ITransactionalOutbox` adapter, so collected domain events stage into the ambient EF transaction.
- For renew, release, and terminal persist on SQLite and the in-memory provider, the store compares `lease_generation` through an Entity Framework concurrency token. When a worker loses the race, the store reports skipped instead of overwriting the new holder.
- Strict comparison includes the `handler` targeting alongside identity, contract, payload, topic, key, correlation, causation, and tenant. Leased envelopes carry the stored `IdempotencyKey` on every EF relational provider, so key readers and FIFO deduplication mapping see the key.

## Concurrency Model

- Provider-specific lease SQL claims due rows for one processor pass, so concurrent workers claim disjoint batches.
- LiteBus never runs EF migrations. The application owns schema creation and migration deployment.

## Observability

- The queue depth gauge is `litebus.outbox.queue.depth`, tagged with `litebus.outbox.status`.
- Processor counters (`leases_acquired`, `dispatch_duration`, `lease_lost`, `persist_skipped`, `persist_rejected`) and the `litebus.outbox.cleanup.errors` counter carry no tags (`none`). Register them through `AddLiteBusOutboxMetrics()`; the instrument names are constants on `LiteBusOutboxTelemetry`.
- There is no schema probe. The application owns migrations.

## Test Coverage

### `LiteBus.Storage.UnitTests`

- `EfCoreOutboxStorageModuleTests` covers single-store registration for all roles and transactional setup enforcement on build.
- `EfCoreOutboxStoreContractTests` inherits `OutboxStoreContractTests` and runs the full outbox contract suite against the EF in-memory provider.
- `OutboxEntityFrameworkCoreModelTests` covers model mapping.
- `EfCoreOutboxFindExistingTests` covers existing-row lookup preference.
- `TransactionalOutboxEnqueueTests` covers typed transactional enqueue staging.

### `LiteBus.Storage.IntegrationTests` (`EntityFrameworkCore/`)

- `EfCoreOutboxStorePostgreSqlContractTests`, `EfCoreOutboxStoreSqlServerContractTests`, `EfCoreOutboxStoreMySqlContractTests`, and `EfCoreOutboxStoreSqliteContractTests` inherit `OutboxStoreContractTests` against each provider.
- `EfCoreOutboxProcessorEndToEndTests` covers publishing an event through the EF store end to end.
- `EfCoreOutboxStoreConcurrencyTests` covers exactly-once concurrent persist.
- `EfCoreOutboxSaveChangesInterceptorIntegrationTests` covers interceptor staging on commit.
- `EfCoreOutboxTransactionalIntegrationTests` covers committing domain and outbox writes together through an existing context.

## Related Docs

- [Outbox Entity Framework Core Storage](../../integrations/outbox-ef-core-storage.md)
- [Domain Events and Unit of Work](../../reliable-messaging/domain-events-and-unit-of-work.md)
- [storage.transactional.writes](storage.transactional.writes.md)
- [storage.efcore.schema-ownership](storage.efcore.schema-ownership.md)
- [storage.outbox.adapter.postgresql](storage.outbox.adapter.postgresql.md)
