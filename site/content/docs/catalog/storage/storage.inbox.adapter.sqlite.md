# Inbox SQLite Adapter

- **ID**: `storage.inbox.adapter.sqlite`
- **Package**: `LiteBus.Inbox.Storage.Sqlite` (feature bridge)
- **Shared dependency**: `LiteBus.Storage.Sqlite` (technology adapter)
- **Summary**: A single `SqliteInboxStore` instance implements all inbox store roles on the native SQLite `litebus_inbox_messages` table, without an ORM.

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
| `ITransactionalInboxStore` | `AddAsync`, `AddBatchAsync` in the ambient or manual SQLite transaction |

## SQLite Behavior

- Register with `inbox.UseSqliteStorage(configure)` inside `AddInbox`, where the action configures a `SqliteInboxModuleBuilder`:

```csharp
inbox.UseSqliteStorage(sqlite => sqlite.UseConnectionString("Data Source=inbox.db"));
```

- The builder selects the connection with `UseConnectionString(connectionString, pragmaOptions)`, `UseConnectionFactory(SqliteConnectionFactory)`, or `UseExistingConnection(SqliteConnection, pragmaOptions)`, replaces store options with `UseOptions(SqliteInboxStoreOptions)`, and registers schema creation on startup with `EnsureSchemaCreationOnStartup()`. Without its own connection, the module builds from the shared defaults registered by `UseSqliteDefaults(...)`.
- The table is configurable through `SqliteInboxStoreOptions.TableName` and defaults to `litebus_inbox_messages`. The schema uses version 1 (`SqliteInboxSchema.CurrentSchemaVersion`).
- `DisableSchemaInitialization()` leaves table creation to a migration pipeline. The store fails validation until the table exists.
- `EnableAmbientTransactionProvider()` registers the ambient path: transactional appends join the `SqliteAmbientTransaction` scope when its database key matches this store. `SqliteTransactionalInboxParticipant` carries the participant through the unit of work.
- `SqliteInboxWorkSignal` wakes the processor when rows commit. Native SQLite writes open `BEGIN IMMEDIATE` transactions, so writers serialize on the database file.
- Schema information reads the recorded version from the SQLite metadata store against expected version 1.

## Concurrency Model

- Lease claims run inside the write transaction, so two processors cannot claim the same row. Renew, release, and terminal persist check the lease owner and generation and report skipped when the lease was lost.

## Observability

- The queue depth gauge is `litebus.inbox.queue.depth`, tagged with `litebus.inbox.status`.
- The schema probe is `inbox.sqlite.schema`.

## Test Coverage

### `LiteBus.Storage.IntegrationTests` (`Sqlite/Inbox/`)

- `SqliteInboxStoreContractTests` inherits the shared inbox contract suite and covers append, lease, persist, replay, query, purge, and diagnostics.
- `SqliteInboxRetentionStoreContractTests` covers retention delete eligibility.
- `SqliteInboxOptionsAndEdgeTests` covers options validation and edge cases.

## Related Docs

- [Reliable Messaging](../../reliable-messaging/README.md)
- [storage.sqlite.shared-infra](storage.sqlite.shared-infra.md)
- [storage.inbox.adapter.postgresql](storage.inbox.adapter.postgresql.md)
- [storage.inbox.adapter.efcore](storage.inbox.adapter.efcore.md)
- [storage.transactional.writes](storage.transactional.writes.md)
