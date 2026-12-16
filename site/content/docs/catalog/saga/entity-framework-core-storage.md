# Entity Framework Core Saga Storage

- **ID**: `saga.ef-core-storage`
- **Name**: Entity Framework Core Saga Storage
- **Maturity**: Extension
- **Summary**: An `ISagaStore` over the application's own `DbContext`, with portable mapping, optimistic concurrency, and an ambient transaction join.

## What It Does

`UseEntityFrameworkCoreStorage<TContext>(configure)` on `SagaModuleBuilder` selects `EfCoreSagaModule<TContext>`. `TContext` implements `ISagaDbContext` and exposes `SagaStates` as a `DbSet<SagaStateEntity>`. The application maps that entity with `modelBuilder.AddLiteBusSagaModel(options, provider)` in `OnModelCreating` and owns the migration.

The store resolves `IDbContextFactory<TContext>` and creates one context per operation. When the store is constructed directly with an ambient `TContext` that has an open transaction, it runs the operation on that context without disposing it, so a saga write commits with the caller's unit of work.

`AddLiteBusSagaModel` applies a composite key over `correlation_id`, `saga_type`, and `tenant_id`, a concurrency token on `optimistic_lock_version`, a status index over `(saga_type, status)`, and the lifecycle columns. The optional `EfCoreStorageProvider` argument selects provider-specific JSON payload types and SQLite UTC tick conversions. When it is omitted, the mapping stays provider-neutral across SQLite, PostgreSQL, SQL Server, MySQL, and InMemory.

The store persists the same fields as the relational adapters: `state_json`, `optimistic_lock_version`, `status`, `status_reason`, `last_applied_message_id`, `created_at`, and `updated_at`. `IsCompleted` is computed from `status`. LiteBus does not create or migrate the table; the application migration does.

## Public Surface

| Surface | Package | Role |
| --- | --- | --- |
| `SagaModuleBuilder.UseEntityFrameworkCoreStorage<TContext>(...)` | `LiteBus.Saga.Storage.EntityFrameworkCore` | Selects the EF Core store for the saga composition |
| `ISagaDbContext` | `LiteBus.Saga.Storage.EntityFrameworkCore` | The application context contract with `DbSet<SagaStateEntity> SagaStates` |
| `SagaEntityFrameworkCoreModelExtensions.AddLiteBusSagaModel(...)` | `LiteBus.Saga.Storage.EntityFrameworkCore` | Maps the saga entity, key, concurrency token, indexes, and columns |
| `EfCoreSagaStore<TContext>` | `LiteBus.Saga.Storage.EntityFrameworkCore` | The EF Core `ISagaStore` implementation |
| `EntityFrameworkCoreSagaStoreOptions` | `LiteBus.Saga.Storage.EntityFrameworkCore` | Schema name, table name, and optional provider |
| `SagaStateEntity` | `LiteBus.Saga.Storage.EntityFrameworkCore` | The persisted saga row |

## Packages

- `LiteBus.Saga.Storage.EntityFrameworkCore`
- `Microsoft.EntityFrameworkCore` (the application supplies the provider and migrations)

## Requires

- `saga.inbox-integration` or `saga.outbox-integration`
- `saga.store`
- An application `DbContext` implementing `ISagaDbContext` and mapped with `AddLiteBusSagaModel`.
- An `IDbContextFactory<TContext>` registration.
- An application migration that creates the saga table.

## Invariants

- A save, atomic save-and-complete, or complete with a stale expected version throws `SagaConcurrencyException`. The version column is configured as a concurrency token.
- `SaveAndCompleteAsync` writes the final state and the completed status in one `SaveChanges` call.
- `status` is required on new rows and `status_reason` is nullable; `IsCompleted` is computed from `status` rather than stored.
- `tenant_id` participates in the composite primary key. A missing or whitespace tenant identifier is stored as an empty string.
- An omitted `TenantId` query or purge predicate includes every tenant. An explicit whitespace predicate selects unscoped rows.
- A purge with no predicate and no `Take` throws `ArgumentException`. A set `Take` deletes at most that many of the oldest matches.
- A store constructed with an ambient context joins that context's open transaction. Without an open transaction it uses the factory, so the caller's uncommitted changes are not visible to the store.
- The table name defaults to `litebus_saga_states`. `SchemaName` is optional; SQLite and MySQL ignore it.

## Non-Goals

- LiteBus does not ship a migration. The application owns its EF Core migrations.
- The store does not encrypt state JSON at rest (see payload encryption on the inbox and outbox axis for message payloads).
- The store does not coordinate a distributed transaction across processes.

## Observability

The EF Core saga store has no dedicated meters.

Use the following instead:

- Monitor the saga table row growth through the application database.
- Run `QueryAsync` and `PurgeAsync` for retention and support tooling.
- Log `SagaConcurrencyException` with the message id and saga definition id.

## References

- [Architecture](../../architecture/README.md)
- [Dependency graph](../../architecture/dependency-graph.md)
- [store](store.md)
- [postgresql-storage](postgresql-storage.md)
- [sqlite-storage](sqlite-storage.md)

## Test Coverage

### Covered Use Cases

#### `EfCoreSagaStoreInMemoryAndConcurrencyTests.SaveAndCompleteAsync_WithInMemoryProvider_ShouldRoundTripState`

- **Use case**: The EF Core store writes final state and completion in one call and reads them back.
- **Test kind**: Integration
- **Description**: The test saves and completes one row through the store with the EF Core InMemory provider.
- **Behavior**: `SaveAndCompleteAsync` writes `state_json` and the completed status together.
- **Expected outcome**: A load returns the final state with `IsCompleted` true.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/EntityFrameworkCore/Saga/`.

#### `EfCoreSagaStoreInMemoryAndConcurrencyTests.SaveAsync_WithStaleExpectedVersion_ShouldThrowConcurrencyException`

- **Use case**: A stale expected version is rejected by the configured concurrency token.
- **Test kind**: Integration
- **Description**: The test saves twice with the same expected version.
- **Behavior**: The first save commits, the second conflicts.
- **Expected outcome**: The second save throws `SagaConcurrencyException`.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/EntityFrameworkCore/Saga/`.

#### `EfCoreSagaStoreInMemoryAndConcurrencyTests.PurgeAsync_WithTake_ShouldRespectBatchLimit`

- **Use case**: A bounded purge removes at most `Take` of the oldest matching rows.
- **Test kind**: Integration
- **Description**: The test creates rows with deterministic timestamps and purges with a limit.
- **Behavior**: The purge orders by update time ascending.
- **Expected outcome**: Exactly the requested number of oldest rows is removed.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/EntityFrameworkCore/Saga/`.

#### `EfCoreSagaStoreInMemoryAndConcurrencyTests.PurgeAsync_WithoutPredicateOrTake_ShouldThrow`

- **Use case**: An unbounded purge is refused.
- **Test kind**: Integration
- **Description**: The test calls `PurgeAsync` with a default filter.
- **Behavior**: The store rejects a filter with no predicate and no `Take`.
- **Expected outcome**: The store throws `ArgumentException`.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/EntityFrameworkCore/Saga/`.

#### `EfCoreSagaAmbientJoinTests.SaveAsync_WhenAmbientTransactionIsOpen_ShouldJoinAndRollBackWithIt`

- **Use case**: A store constructed with an ambient context writes inside the caller's transaction.
- **Test kind**: Unit
- **Description**: The test opens a transaction on a scoped context and calls `SaveAsync` through a store built with that context.
- **Behavior**: The write joins the open transaction.
- **Expected outcome**: Rolling back the caller's transaction removes the saga row.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `EfCoreSagaAmbientJoinTests.SaveAsync_WhenNoAmbientTransactionIsOpen_ShouldUseFactoryContext`

- **Use case**: Without an ambient transaction the store uses the factory and does not reuse the caller's context.
- **Test kind**: Unit
- **Description**: The test supplies a scoped context with no open transaction.
- **Behavior**: The store creates its own context from the factory.
- **Expected outcome**: The caller's uncommitted changes stay invisible to the store.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `EfCoreSagaStoreSqliteContractTests`

- **Use case**: The EF Core store satisfies the shared saga store contract on a real relational provider.
- **Test kind**: Integration
- **Description**: The suite runs the shared contract cases against SQLite.
- **Behavior**: Load, save, atomic save-and-complete, complete, query, and purge run through `ISagaStore`.
- **Expected outcome**: Version checks, status transitions, and retention behavior match the other shipped stores.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/EntityFrameworkCore/Saga/`.

### Untested Use Cases

| Use case | Supported? | Gap | Suggested test kind | Priority |
| --- | --- | --- | --- | --- |
| Provider-specific JSON column types on SQL Server and PostgreSQL | Yes | Only SQLite and InMemory providers are exercised | Integration | Low |

### Out-of-Scope Use Cases

- Database migration generation.
- Encryption of state JSON at rest.
