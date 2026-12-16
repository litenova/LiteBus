# SQLite Outbox Storage

`LiteBus.Outbox.Storage.Sqlite` provides `SqliteOutboxStore`, which persists queued outbox messages in a SQLite database at schema version 1 so the outbox processor can lease and publish them from durable rows instead of process memory.

For transactional enqueue (`ITransactionalOutbox`), see [Transactional Messaging Writes](../reliable-messaging/transactional-writes.md).

## Install

Reference `LiteBus.Outbox` and `LiteBus.Outbox.Storage.Sqlite`. The package builds on the shared `LiteBus.Storage.Sqlite` connection and schema helpers, so no database server is required.

## Register

```csharp
var connectionString = "Data Source=orders.db";

services.AddLiteBus(builder =>
{
    builder.AddMessaging(_ => { });
    builder.AddOutbox(outbox =>
    {
        outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
        outbox.UseSqliteStorage(sqlite => sqlite.UseConnectionString(connectionString));
        outbox.UseInProcessDispatch();
        outbox.EnableOutboxProcessor();
    });
});
```

`UseSqliteStorage` on `OutboxModuleBuilder` registers `SqliteOutboxModule` as the outbox storage. It accepts a configuration action over `SqliteOutboxModuleBuilder`, a connection string, or an existing `SqliteConnectionFactory`. The configuration action also accepts an existing `SqliteConnection` through `UseConnection`.

## Schema Ownership

The module creates the outbox table at host startup by default, because `EnsureSchemaCreationOnStartup` defaults to `true`. Call `DisableSchemaInitialization()` on `SqliteOutboxModuleBuilder` when a migration pipeline owns the table, and render the same script with `SqliteOutboxSchema.GetCreateScript(options)`, apply it with `SqliteOutboxSchema.EnsureAsync`, or validate an existing table with `SqliteOutboxSchema.ValidateAsync`. The `outbox.sqlite.schema` diagnostic probe reports whether the table matches schema version 1.

## Options

| Option | Default | Notes |
| --- | --- | --- |
| `TableName` | `litebus_outbox_messages` | Outbox table name |
| `MetadataTableName` | `litebus_schema_versions` | Shared schema version metadata table |
| `TerminalRetention` | `null` | Retention for terminal rows when the processor purges them |
| `EnsureSchemaCreationOnStartup` | `true` | Creates or upgrades the table when the host starts |
| `ValidateSchemaCreationOnStartup` | `true` | Validates the table at startup, including validate-only startup when creation is disabled |
| `ValidateIndexesOnStartup` | `true` | Verifies the required indexes during validation |

Pass options with `UseOptions(SqliteOutboxStoreOptions)` on the module builder. When several SQLite modules share one database file, register the shared defaults once with `UseSqliteDefaults` before the outbox module and configure this module without a connection of its own. Call `EnableAmbientTransactionProvider()` to register the scoped transactional participant, so an enqueue can join a caller-owned SQLite transaction instead of committing on its own connection.

## Limitations

SQLite serializes writers, so this store suits single-host deployments. A database file does not coordinate hosts on different machines. Use PostgreSQL storage when several hosts must lease from one store. The default `SqlitePragmaOptions` use WAL journaling, a 15 second busy timeout, and an in-process write gate.

## Related Docs

- [Outbox Entity Framework Core Storage](outbox-ef-core-storage.md)
- [Outbox Marten Storage](outbox-marten-storage.md)
- [SQLite Inbox Storage](sqlite-inbox-storage.md)
- [PostgreSQL Schema Management](postgresql-schema-management.md)
- [Outbox](../reliable-messaging/outbox.md)
