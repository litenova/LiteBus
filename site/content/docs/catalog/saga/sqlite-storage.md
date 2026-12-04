# SQLite Saga Storage

- **ID**: `saga.sqlite-storage`
- **Name**: SQLite Saga Storage
- **Maturity**: Extension
- **Summary**: A SQLite `ISagaStore` with schema bootstrap, a version 1 to version 2 upgrade, tenant-scoped keys, and optimistic locking.

## What It Does

`SqliteSagaStore` persists saga instances in `litebus_sagas` by default (configurable table name). The primary key is tenant-scoped: `correlation_id`, `saga_type` (saga definition id), and `tenant_id`. State is JSON in `state_json`. `optimistic_lock_version` holds the version that concurrent updates compare. `status` and `status_reason` hold the lifecycle state, and `last_applied_message_id` records the most recent durable message applied to the row so a repeated delivery can be ignored safely.

`UseSqliteStorage(configure)` on `SagaModuleBuilder` selects `SqliteSagaModule`. The callback configures a connection factory, connection string, connection, or shared `SqliteConnectionOptions`, and the store options.

Schema version **2** defines the current saga table. `EnsureAsync` upgrades a version 1 table by adding `status` and `status_reason`, backfilling `status = 3` for rows whose `is_completed` flag was set, dropping the completed index, and then dropping `is_completed`. Schema bootstrap records the applied version in the shared metadata table (`litebus_schema_versions` by default).

`SqliteSagaSchemaDiagnosticCheck` registers as `saga.sqlite.schema` and validates the table against the current schema version. It reports `Healthy` when the version and columns match and `Unhealthy` with the expected and actual version when they do not.

`EnableAmbientTransactionProvider()` registers a scoped `SqliteTransactionalSagaStore` for application code that already runs inside an `ISqliteTransactionProvider` unit of work. The singleton `ISagaStore` used by the dispatch hook is unchanged.

## Public Surface

| Surface | Package | Role |
| --- | --- | --- |
| `SagaModuleBuilder.UseSqliteStorage(...)` | `LiteBus.Saga.Storage.Sqlite` | The nested durable saga storage selection |
| `SqliteSagaModuleBuilder` | `LiteBus.Saga.Storage.Sqlite` | Configures the connection, store options, schema init toggle, and ambient transaction mode |
| `SqliteSagaStoreOptions` | `LiteBus.Saga.Storage.Sqlite` | Table name, startup ensure and validate flags, metadata table, and index validation |
| `SqliteSagaStore` | `LiteBus.Saga.Storage.Sqlite` | The SQLite `ISagaStore` implementation |
| `SqliteSagaSchema.EnsureAsync/ValidateAsync` | `LiteBus.Saga.Storage.Sqlite` | Schema bootstrap, version 1 to version 2 upgrade, and drift verification |
| `SqliteSagaSchemaDiagnosticCheck` | `LiteBus.Saga.Storage.Sqlite` | The `saga.sqlite.schema` diagnostic probe |
| `SqliteTransactionalSagaStore` | `LiteBus.Saga.Storage.Sqlite` | Scoped store that joins the caller's transaction when enabled |

## Packages

- `LiteBus.Saga.Storage.Sqlite`
- `LiteBus.Storage.Sqlite` (shared schema infrastructure)

## Requires

- `saga.inbox-integration` or `saga.outbox-integration`
- `saga.store`
- A SQLite database file, connection, or connection factory.

## Invariants

- Optimistic updates compare `optimistic_lock_version` on save, atomic save-and-complete, and complete.
- When the hook supplies one, save and complete operations update `last_applied_message_id` with the durable message identifier.
- `status` is required on new rows and `status_reason` is nullable; `IsCompleted` is computed from `status` rather than stored.
- `tenant_id` participates in the primary key. A missing or whitespace tenant identifier is stored as an empty string.
- An omitted `TenantId` query or purge predicate includes every tenant. An explicit whitespace predicate selects unscoped rows.
- A purge with no predicate and no `Take` throws `ArgumentException`. A set `Take` deletes at most that many of the oldest matches.
- `EnsureSchemaCreationOnStartup` defaults to `true`. `ValidateSchemaCreationOnStartup` defaults to `false`. Startup validation is opt-in.
- The saga table is separate from inbox and outbox rows. Saga persistence and the terminal update do not share a transaction unless the application supplies an ambient transaction provider.

## Non-Goals

- The store does not encrypt state JSON at rest (see payload encryption on the inbox and outbox axis for message payloads).
- The store does not coordinate a distributed transaction across processes. Optimistic concurrency is the cross-process fence.

## Observability

The SQLite saga store has no dedicated meters. The `saga.sqlite.schema` probe reports schema drift to the host manifest.

Use the following instead:

- Monitor `litebus_sagas` (or configured table) row growth.
- Run `QueryAsync` and `PurgeAsync` for retention and support tooling.
- Register `saga.sqlite.schema` as a diagnostic probe on the host manifest.

## References

- [Architecture](../../architecture/README.md)
- [Dependency graph](../../architecture/dependency-graph.md)
- [store](store.md)
- [postgresql-storage](postgresql-storage.md)

## Test Coverage

### Covered Use Cases

#### `SqliteSagaStoreContractTests`

- **Use case**: The SQLite store satisfies the shared durable saga store contract.
- **Test kind**: Integration
- **Description**: The suite runs the shared contract cases against a live SQLite database.
- **Behavior**: Load, save, atomic save-and-complete, complete, query, and purge run through `ISagaStore`.
- **Expected outcome**: Version checks, status transitions, and retention behavior match the other shipped stores.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/Sqlite/Saga/`.

#### `SqliteSagaSchemaUpgradeTests.EnsureAsync_WhenVersion1TableExists_ShouldUpgradeToVersion2AndPreserveRows`

- **Use case**: A deployment upgrading an existing version 1 saga table keeps every row and gains the lifecycle columns.
- **Test kind**: Integration
- **Description**: The test creates a version 1 table with a completed row, then runs `SqliteSagaSchema.EnsureAsync`.
- **Behavior**: `EnsureAsync` adds `status` and `status_reason`, backfills `status = 3` for completed rows, and drops `is_completed`.
- **Expected outcome**: The row survives and loads as completed through the version 2 store.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/Sqlite/Saga/`.

#### `SqliteSagaWalConcurrencyTests.SaveAsync_WhenWalWritersRace_ShouldCommitOneAndReportSagaConcurrencyException`

- **Use case**: Two SQLite writers racing on one row leave one winner and report a typed conflict to the loser.
- **Test kind**: Integration
- **Description**: The test opens write-ahead-logging connections and saves the same expected version from two writers.
- **Behavior**: The store compares `optimistic_lock_version` in the update predicate.
- **Expected outcome**: One save commits, the other throws `SagaConcurrencyException`.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/Sqlite/Saga/`.

#### `SqliteSagaWalConcurrencyTests.UseSqliteStorage_ShouldRegisterTheSqliteSagaStore`

- **Use case**: The builder selection registers the SQLite store as the composition's `ISagaStore`.
- **Test kind**: Integration
- **Description**: The test builds the saga module with `UseSqliteStorage` and resolves the store.
- **Behavior**: The selected storage module registers one store instance.
- **Expected outcome**: `ISagaStore` resolves to `SqliteSagaStore`.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/Sqlite/Saga/`.

#### `SqliteSagaWalConcurrencyTests.PurgeAsync_WithTake_ShouldBoundBatchesAndNormalizeUnscopedTenants`

- **Use case**: A bounded purge removes the oldest matches and normalizes an unscoped tenant.
- **Test kind**: Integration
- **Description**: The test creates rows across tenants and purges with `Take`.
- **Behavior**: The purge orders by update time ascending and writes the empty tenant identifier for unscoped rows.
- **Expected outcome**: The batch size is bounded and a whitespace tenant predicate selects unscoped rows.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/Sqlite/Saga/`.

### Untested Use Cases

| Use case | Supported? | Gap | Suggested test kind | Priority |
| --- | --- | --- | --- | --- |
| `saga.sqlite.schema` reports drift after a manual table change | Yes | The probe is exercised for the healthy path | Integration | Low |
| Ambient transaction mode commits saga and outbox rows together | Yes | Covered by store-level SQLite tests only | Integration | Low |

### Out-of-Scope Use Cases

- Migration of incompatible existing saga tables.
- Encryption of state JSON at rest.
