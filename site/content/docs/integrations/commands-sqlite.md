# SQLite Command Stores

`LiteBus.Commands.Storage.Sqlite` provides `SqliteUnitOfWork` and `SqliteIdempotencyStore` for command mediation on a SQLite database, and `LiteBus.Commands.Storage.EntityFrameworkCore` provides the matching Entity Framework Core unit of work and idempotency store on an application `DbContext`.

For declaring keys and how the shortcut and completion handler settle them, see [In-Process Idempotency](../concepts/idempotency.md).

## Install

Reference `LiteBus.Commands` with `LiteBus.Commands.Storage.Sqlite` for the SQLite stores, or with `LiteBus.Commands.Storage.EntityFrameworkCore` for the Entity Framework Core stores. The SQLite packages build on the shared `LiteBus.Storage.Sqlite` helpers, so no database server is required.

## Register the SQLite Stores

```csharp
var connectionString = "Data Source=orders.db";

services.AddLiteBus(builder =>
{
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(ApplyPaymentCommand).Assembly);
        commands.EnableIdempotency();
        commands.UseSqliteUnitOfWork(connectionString);
        commands.UseSqliteIdempotencyStore(connectionString);
    });
});
```

`UseSqliteUnitOfWork` registers `SqliteUnitOfWork` as the command unit of work. It accepts no arguments, a connection string with optional `SqlitePragmaOptions`, an existing `SqliteConnectionFactory`, or a configuration action over `SqliteUnitOfWorkModuleBuilder`. The parameterless overload builds on the shared SQLite defaults from `UseSqliteDefaults` when they are registered, so one `UseSqliteDefaults` call can supply the connection for the unit of work, the idempotency store, and the durable messaging stores.

`UseSqliteIdempotencyStore` registers the store as a child module of the command module, so it is composed inside `AddCommands` and cannot be registered without the axis whose shortcuts claim through it. It accepts a connection string with optional pragma options, or a configuration action over `SqliteIdempotencyModuleBuilder` with `UseConnectionString`, `UseConnectionFactory`, `UseConnectionOptions`, `UseExistingConnection`, and `UseOptions`. The module registers `IIdempotencyStore` as a singleton. An application that registers its own `IIdempotencyStore` should not add this module.

## Claim Behavior

A claim inserts the key with its fingerprint and lets the primary key refuse the duplicate. An insert that lands is granted with a claim token fenced into the row. An insert refused by a row already marked applied reports the stored payload for the repeat. It reports a fingerprint mismatch when the stored fingerprint and the incoming one are both set and differ. An insert refused by a row still waiting to settle reports in-flight. The pipeline denies the delivery with `idempotency.in-flight`, so the caller retries after the first delivery settles.

A completion or release lands only while the row still carries the token the caller was granted. A settle that arrives after a takeover is a no-op, and completing a key the caller does not hold inserts nothing. An unsettled claim blocks its key until `ClaimTimeout` passes, five minutes by default, and is then taken over by the next claimant. The timeout must be positive.

## SQLite Schema and Options

The idempotency table defaults to `litebus_idempotency_keys` at schema version 1 and is created at host startup by default. `SqliteIdempotencyStoreOptions` carries `TableName`, `ClaimTimeout` (five minutes by default), `MetadataTableName` (`litebus_schema_versions`), `EnsureSchemaCreationOnStartup` (`true`), and `ValidateSchemaCreationOnStartup` (`false`). Call `DisableSchemaInitialization()` on `SqliteIdempotencyModuleBuilder` when a migration pipeline owns the table, and render the same script with `SqliteIdempotencySchema.GetCreateScript(options)`. The `commands.idempotency.sqlite.schema` diagnostic probe reports whether the table matches schema version 1.

## Entity Framework Core Stores

`UseEntityFrameworkCoreUnitOfWork<TContext>` registers `EfCoreUnitOfWork<TContext>` as the command unit of work. `UseEntityFrameworkCoreIdempotencyStore<TContext>` registers the Entity Framework Core idempotency store as a child module of the command module. `TContext` must derive from `DbContext` and implement `IIdempotencyDbContext`. The application owns the tables through EF migrations: apply `AddLiteBusIdempotencyModel` in `OnModelCreating` so the table matches the store.

```csharp
services.AddLiteBus(builder =>
{
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(ApplyPaymentCommand).Assembly);
        commands.EnableIdempotency();
        commands.UseEntityFrameworkCoreUnitOfWork<AppDbContext>();
        commands.UseEntityFrameworkCoreIdempotencyStore<AppDbContext>(options =>
        {
            options.ClaimTimeout = TimeSpan.FromMinutes(10);
        });
    });
});
```

`EntityFrameworkCoreIdempotencyStoreOptions` carries `SchemaName` (`null` by default), `TableName` (`litebus_idempotency_keys`), `ClaimTimeout` (five minutes by default), and `Provider` (`null` by default), which selects the provider column types when the model is configured. Pass the same options instance to the store registration and to `AddLiteBusIdempotencyModel` so the migration and the store target the same table.

## Recurring Lease Stores

The matching recurring stores are `UseSqliteRecurringLease` from `LiteBus.Commands.Recurring.Storage.Sqlite` and `UseEntityFrameworkCoreRecurringLease<TContext>` from `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore`. See [Recurring Commands](recurring-commands.md) for registration and options.

## Limitations

Each SQLite store call runs on its own connection unless the ambient transaction provider is enabled, so the claim is not atomic with the change the handler applies. A crash between the claim commit and the handler commit leaves the key claimed for work that never happened. Commands whose handler joins an application transaction should claim through that same unit of work with a store that can see it. SQLite serializes writers, so these stores suit single-host deployments.

## Related Docs

- [In-Process Idempotency](../concepts/idempotency.md)
- [PostgreSQL Idempotency Store](commands-postgresql-idempotency-store.md)
- [Marten Unit of Work, Idempotency, and Audit](commands-marten.md)
- [Recurring Commands](recurring-commands.md)
