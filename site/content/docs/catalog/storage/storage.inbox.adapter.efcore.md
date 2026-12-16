# Inbox Entity Framework Core Adapter

- **ID**: `storage.inbox.adapter.efcore`
- **Package**: `LiteBus.Inbox.Storage.EntityFrameworkCore` (feature bridge)
- **Shared dependency**: `LiteBus.Storage.EntityFrameworkCore` (technology adapter)
- **Summary**: A single `EfCoreInboxStore` instance implements all inbox store roles on `DbSet<InboxMessageEntity>` through Entity Framework Core, using factory-created operation contexts and provider-specific leasing for PostgreSQL, SQL Server, MySQL, SQLite, and the EF in-memory provider (used by the contract tests).

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IInboxStore` | `AddAsync`, `AddBatchAsync` |
| `IInboxLeaseStore` | `LeasePendingAsync`, `RenewLeaseAsync`, `ReleaseLeaseAsync` (via `ILeaseRenewable`) |
| `IInboxStateWriter` | `PersistAsync` |
| `IInboxDeadLetterStore` | `RequeueAsync` |
| `IInboxRetentionStore` | `DeleteCompletedOlderThanAsync` |
| `IInboxDiagnosticsStore` | `GetStatusCountsAsync`, `GetSchemaInfoAsync` |
| `IInboxMessageQuery` and `IInboxPurgeStore` | `QueryAsync`, `PurgeAsync` |
| `ITransactionalInbox<TContext>` | `AcceptAsync`, `AcceptBatchAsync` on the caller `DbContext` |

## Entity Framework Core Behavior

- Register with `inbox.UseEntityFrameworkCoreStorage(o => o.UseDbContext<AppDbContext>())` inside `AddInbox`, where `AppDbContext` implements `IInboxDbContext`. The default table is `public.litebus_inbox_messages`.

```csharp
inbox.UseEntityFrameworkCoreStorage(o =>
{
    o.UseDbContext<AppDbContext>();
    o.EnableSaveChangesInterceptor();
});
```

- One store instance is registered for all inbox store roles and opens an operation context through `IDbContextFactory<TContext>` for auto-commit operations, which call `SaveChanges`.
- Transactional patterns: a typed writer through `ITransactionalInbox<TContext>` (see [storage.transactional.writes](storage.transactional.writes.md)), `UseExistingDbContext` for staging on a caller-owned context, and `EnableSaveChangesInterceptor()`, accepted through an interceptor before `SaveChanges`. The interceptor must also be added to `DbContextOptions` in application startup.
- `EntityFrameworkCoreInboxStoreOptions` sets schema, table, and the lease provider override. LiteBus does not create or migrate EF schema (see [storage.efcore.schema-ownership](storage.efcore.schema-ownership.md)); the application maps the tables by calling `GetModelBuilderConfiguration()` from `OnModelCreating`.
- Any EF relational provider that `EfCoreStorageProvider` supports (PostgreSQL, SQL Server, MySQL, and SQLite), plus the EF in-memory provider used by the contract tests.
- Model configuration must match store expectations (column names, indexes, filtered idempotency index). Batch inserts that fail after a concurrent commit resolve stored rows as `AlreadyAccepted` and re-insert rolled-back rows; persistent failures surface with the original database error chained.
- Transactional batch staging rejects strict same-identifier duplicates with changed payloads before anything is staged. Single-add strict checks apply to rows staged on the same context, so a differing staged duplicate throws `IdempotencyConflictException` like the batch and persisted paths.
- On SQLite and the in-memory provider, tracked renew, release, and terminal persist compare `lease_generation` through an Entity Framework concurrency token. A lost race reports skipped instead of overwriting the new holder.
- A null tenant filter leaves query, purge, and lease unrestricted. An empty tenant filter matches only unscoped rows.

## Concurrency Model

- Provider-specific lease SQL claims due rows for one processor pass. MySQL leasing uses a chronological index with skip-locked `READ COMMITTED` transactions. SQLite uses UTC-tick timestamp columns and serializable file transactions.
- Auto-commit operations use factory-created contexts. Transactional paths use the caller context.

## Observability

- The queue depth gauge is `litebus.inbox.queue.depth`, tagged with `litebus.inbox.status`.
- Processor counters (`leases_acquired`, `dispatch_duration`, `lease_lost`, `persist_skipped`, `persist_rejected`) and the `litebus.inbox.cleanup.errors` counter carry no tags (`none`). Register through `AddLiteBusInboxMetrics()`; the constants live on `LiteBusInboxTelemetry`.
- There is no schema probe. The application owns migrations, so schema state is visible in the migration history rather than in a LiteBus check.

## Test Coverage

### `LiteBus.Storage.UnitTests`

- `EfCoreInboxStorageModuleTests` covers single-store registration for all roles, save-changes interceptor registration, and transactional setup enforcement on build.
- `EfCoreInboxStoreContractTests` inherits `InboxStoreContractTests` and runs the full inbox contract suite against the EF in-memory provider.
- `InboxEntityFrameworkCoreModelTests` covers model mapping, including `GetModelBuilderConfiguration_ShouldMapCustomSchemaAndTable` for custom schema and table names.
- `EfCoreInboxStoreParityTests` covers tenant-filtered leasing.
- `EfCoreInboxSaveChangesInterceptorRollbackTests` covers rollback staging.
- `TransactionalInboxAcceptTests` covers typed transactional accept and strict duplicate rejection before staging.
- `EfCoreInboxBatchRecoveryTests` covers concurrent batch overlap recovery and original error surfacing.

### `LiteBus.Storage.IntegrationTests` (`EntityFrameworkCore/`)

- `EfCoreInboxStorePostgreSqlContractTests`, `EfCoreInboxStoreSqlServerContractTests`, `EfCoreInboxStoreMySqlContractTests`, and `EfCoreInboxStoreSqliteContractTests` inherit `InboxStoreContractTests` against each provider.
- `EfCoreInboxProcessorEndToEndTests` covers executing a scheduled command through the EF store end to end.

## Related Docs

- [Inbox Entity Framework Core Storage](../../integrations/inbox-ef-core-storage.md)
- [Transactional Messaging Writes](../../reliable-messaging/transactional-writes.md)
- [storage.transactional.writes](storage.transactional.writes.md)
- [storage.efcore.schema-ownership](storage.efcore.schema-ownership.md)
- [storage.inbox.adapter.postgresql](storage.inbox.adapter.postgresql.md)
