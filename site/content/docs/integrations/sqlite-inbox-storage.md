# SQLite Inbox Storage

`LiteBus.Inbox.Storage.Sqlite` provides `SqliteInboxStore`, which persists accepted inbox messages in a SQLite database at schema version 1 so the inbox processor can lease and dispatch them from durable rows instead of process memory.

For transactional accept (`ITransactionalInbox`), see [Transactional Messaging Writes](../reliable-messaging/transactional-writes.md).

## Install

Reference `LiteBus.Inbox` and `LiteBus.Inbox.Storage.Sqlite`. The package builds on the shared `LiteBus.Storage.Sqlite` connection and schema helpers, so no database server is required.

## Register

```csharp
var connectionString = "Data Source=orders.db";

services.AddLiteBus(builder =>
{
    builder.AddMessaging(_ => { });
    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<ShipOrderCommand>("orders.commands.ship", 1);
        inbox.UseSqliteStorage(sqlite => sqlite.UseConnectionString(connectionString));
        inbox.UseInProcessDispatch();
        inbox.EnableInboxProcessor();
    });
});
```

`UseSqliteStorage` on `InboxModuleBuilder` registers `SqliteInboxModule` as the inbox storage. The configuration action runs on `SqliteInboxModuleBuilder`, which accepts a connection string, an existing `SqliteConnectionFactory`, or an existing `SqliteConnection`, and then store options.

## Schema Ownership

The module creates the inbox table at host startup by default, because `EnsureSchemaCreationOnStartup` defaults to `true`. Call `DisableSchemaInitialization()` on `SqliteInboxModuleBuilder` when a migration pipeline owns the table, and render the same script with `SqliteInboxSchema.GetCreateScript(options)`, apply it with `SqliteInboxSchema.EnsureAsync`, or validate an existing table with `SqliteInboxSchema.ValidateAsync`. The `inbox.sqlite.schema` diagnostic probe reports whether the table matches schema version 1.

## Options

| Option | Default | Notes |
| --- | --- | --- |
| `TableName` | `litebus_inbox_messages` | Inbox table name |
| `MetadataTableName` | `litebus_schema_versions` | Shared schema version metadata table |
| `TerminalRetention` | `null` | Retention for terminal rows when the processor purges them |
| `UseWorkSignal` | `true` | Wakes the processor when a row is accepted instead of waiting for the poll interval |
| `EnsureSchemaCreationOnStartup` | `true` | Creates or upgrades the table when the host starts |
| `ValidateSchemaCreationOnStartup` | `true` | Validates the table at startup, including validate-only startup when creation is disabled |
| `ValidateIndexesOnStartup` | `true` | Verifies the required indexes during validation |

Pass options with `UseOptions(SqliteInboxStoreOptions)` on the module builder. When several SQLite modules share one database file, register the shared defaults once with `UseSqliteDefaults` before the inbox module and configure this module without a connection of its own. Call `EnableAmbientTransactionProvider()` to register the scoped transactional participant, so an accept can join a caller-owned SQLite transaction instead of committing on its own connection.

## Limitations

SQLite serializes writers, so this store suits single-host deployments. A database file does not coordinate hosts on different machines. Use PostgreSQL storage when several hosts must lease from one store. The default `SqlitePragmaOptions` use WAL journaling, a 15 second busy timeout, and an in-process write gate.

## Related Docs

- [Inbox Entity Framework Core Storage](inbox-ef-core-storage.md)
- [SQLite Outbox Storage](sqlite-outbox-storage.md)
- [PostgreSQL Schema Management](postgresql-schema-management.md)
- [Inbox](../reliable-messaging/inbox.md)
