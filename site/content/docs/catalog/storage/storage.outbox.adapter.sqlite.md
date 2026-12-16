# Outbox SQLite Adapter

- **ID**: `storage.outbox.adapter.sqlite`
- **Package**: `LiteBus.Outbox.Storage.Sqlite` (feature bridge)
- **Shared dependency**: `LiteBus.Storage.Sqlite` (technology adapter)
- **Summary**: A single `SqliteOutboxStore` instance implements all outbox store roles on the native SQLite `litebus_outbox_messages` table, without an ORM.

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
| `ITransactionalOutboxStore` | `AddAsync`, `AddBatchAsync` in the ambient or manual SQLite transaction |

`IOutboxTargetedLeaseStore` is a separate interface from `IOutboxLeaseStore`, so third-party stores keep compiling without it. `EnableImmediateDispatch` requires it and fails at composition with `LiteBusConfigurationException` when the registered store does not implement it.

## SQLite Behavior

- Register with `outbox.UseSqliteStorage(configure)` inside `AddOutbox`, or with the connection-string and connection-factory overloads:

```csharp
outbox.UseSqliteStorage("Data Source=outbox.db");
outbox.UseSqliteStorage(connectionFactory);
```

- The `SqliteOutboxModuleBuilder` configuration action selects the connection with `UseConnectionString(...)`, `UseConnectionFactory(SqliteConnectionFactory)`, or `UseConnection(...)`, replaces store options with `UseOptions(SqliteOutboxStoreOptions)`, and registers schema creation on startup with `EnsureSchemaCreationOnStartup()`. Without its own connection, the module builds from the shared defaults registered by `UseSqliteDefaults(...)`.
- The table is configurable through `SqliteOutboxStoreOptions.TableName` and defaults to `litebus_outbox_messages`. The schema uses version 1 (`SqliteOutboxSchema.CurrentSchemaVersion`).
- `DisableSchemaInitialization()` leaves table creation to a migration pipeline. The store fails validation until the table exists.
- `EnableAmbientTransactionProvider()` registers the ambient path: transactional appends join the `SqliteAmbientTransaction` scope when its database key matches this store. `SqliteTransactionalOutboxParticipant` carries the participant through the unit of work.
- Targeted lease (`LeaseByIdAsync`) claims only the listed messages that are `Pending`, `Failed`, or `Publishing` with an expired lease, regardless of `VisibleAfter`. Targeted release (`ReleaseByIdAsync`) returns one leased message to the processor, fenced by owner and lease generation: it sets `VisibleAfter`, decrements the attempt count, and returns the message to pending (or failed when it already carries an error).
- `SqliteOutboxWorkSignal` wakes the processor when rows commit. Native SQLite writes open `BEGIN IMMEDIATE` transactions, so writers serialize on the database file.
- Schema information reads the recorded version from the SQLite metadata store against expected version 1.

## Concurrency Model

- Lease claims run inside the write transaction, so two processors cannot claim the same row. Renew, release, and terminal persist check the lease owner and generation and report skipped when the lease was lost.

## Observability

- The queue depth gauge is `litebus.outbox.queue.depth`, tagged with `litebus.outbox.status`.
- The schema probe is `outbox.sqlite.schema`.

## Test Coverage

### `LiteBus.Storage.IntegrationTests` (`Sqlite/Outbox/`)

- `SqliteOutboxStoreContractTests` inherits the shared outbox contract suite and covers append, lease (including targeted lease by identifier), persist, replay, retention, and diagnostics.
- `SqliteOutboxOptionsAndEdgeTests` covers options validation and edge cases.
- `SqliteOutboxWalConcurrencyTests` covers concurrent writers under WAL journal mode.

## Related Docs

- [Reliable Messaging](../../reliable-messaging/README.md)
- [storage.sqlite.shared-infra](storage.sqlite.shared-infra.md)
- [storage.outbox.adapter.postgresql](storage.outbox.adapter.postgresql.md)
- [storage.outbox.adapter.efcore](storage.outbox.adapter.efcore.md)
- [storage.transactional.writes](storage.transactional.writes.md)
