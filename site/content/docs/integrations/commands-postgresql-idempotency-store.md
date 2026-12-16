# PostgreSQL Idempotency Store

`LiteBus.Commands.Storage.PostgreSql` provides `PostgreSqlIdempotencyStore`, an `IIdempotencyStore` that remembers command idempotency keys in a PostgreSQL table so a key claimed on one host is visible to every other host. Use it when commands are mediated on more than one process and a repeat must be answered without running the work again.

For declaring keys and how the shortcut and completion handler settle them, see [In-Process Idempotency](../concepts/idempotency.md).

## Install

Reference `LiteBus.Commands` and `LiteBus.Commands.Storage.PostgreSql`. The storage package targets PostgreSQL through Npgsql and the shared PostgreSQL schema helpers.

## Register

```csharp
var connectionString = "Host=localhost;Database=orders";

services.AddLiteBus(builder =>
{
    builder.AddMessaging(_ => { });
    builder.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(ApplyPaymentCommand).Assembly);
        commands.EnableIdempotency();
        commands.UsePostgreSqlIdempotencyStore(pg =>
        {
            pg.UseConnectionString(connectionString);
            pg.UseOptions(new PostgreSqlIdempotencyStoreOptions
            {
                SchemaName = "public",
                TableName = "litebus_idempotency_keys"
            });
        });
    });
});
```

`UsePostgreSqlIdempotencyStore` registers the store as a child module of the command module, so it is composed inside `AddCommands` and cannot be registered without the axis whose shortcuts claim through it. `UseConnectionString` creates a data source the module owns and disposes with the container. `UseDataSource` uses an application-owned `NpgsqlDataSource` the module leaves alone. The module registers `IIdempotencyStore` as a singleton. An application that registers its own `IIdempotencyStore` should not add this module.

## Claim Behavior

A claim inserts the key with its fingerprint and lets the primary key refuse the duplicate. An insert that lands is granted with a claim token fenced into the row. An insert refused by a row already marked applied reports the stored payload for the repeat. It reports a fingerprint mismatch when the stored fingerprint and the incoming one are both set and differ. An insert refused by a row still waiting to settle reports in-flight. The pipeline denies the delivery with `idempotency.in-flight`, so the caller retries after the first delivery settles.

A completion or release lands only while the row still carries the token the caller was granted. A settle that arrives after a takeover is a no-op, and completing a key the caller does not hold inserts nothing.

The PostgreSQL, Marten, SQLite, and Entity Framework Core stores answer a held key the same way, because idempotency exists to decide deliveries that race across processes. The in-memory store is still a test double. It forgets on restart and shares nothing across processes, so it cannot answer for the system.

## Claim Timeout

An unsettled claim blocks its key until `ClaimTimeout` passes, five minutes by default. A claimant that crashes without settling would otherwise block its key until an operator intervenes, so a claim older than the timeout is taken over. The new caller refreshes the row with a new token and is granted the key. The takeover compares the `claimed_at` value it read, so two callers racing to take over the same expired claim cannot both win. Keep the timeout comfortably longer than the slowest mediation that claims through the store, so a live claimant always settles first. The timeout must be positive. Zero or negative is rejected when the module builds, because it would make every unsettled claim immediately takeover-eligible.

```csharp
pg.UseOptions(new PostgreSqlIdempotencyStoreOptions
{
    SchemaName = "public",
    TableName = "litebus_idempotency_keys",
    ClaimTimeout = TimeSpan.FromMinutes(10)
});
```

## Retention

Nothing expires an applied key. The store grows by one row per applied key until the application purges rows whose repeats are no longer expected, using `completed_at` as the cutoff. A crashed claimant leaves its row unsettled rather than applied. That key is taken over once its claim outlasts `ClaimTimeout` instead of staying blocked.

## SQLite and Entity Framework Core Stores

Two more shipped stores answer held keys the same way. `UseSqliteIdempotencyStore` on `CommandModuleBuilder` registers the SQLite store from `LiteBus.Commands.Storage.Sqlite`, and `UseEntityFrameworkCoreIdempotencyStore<TContext>` registers the Entity Framework Core store from `LiteBus.Commands.Storage.EntityFrameworkCore` on an application `DbContext` that implements `IIdempotencyDbContext`. See [SQLite Command Stores](commands-sqlite.md) for registration, options, and model configuration.

## Schema Management

The table defaults to `public.litebus_idempotency_keys` at schema version 1. It holds `idempotency_key` as the primary key, the recorded `payload`, the `fingerprint` the key was claimed with, the `claim_token` fencing the current claim, the `is_completed` flag that separates an in-flight claim from an applied key, and `claimed_at` and `completed_at` timestamps. Schema creation follows the same three ownership models as the other PostgreSQL stores, and the `idempotency.postgresql.schema` probe reports whether the table matches the expected version. See [PostgreSQL Schema Management](postgresql-schema-management.md).

## Limitations

Each store call runs on its own connection, so the claim is not atomic with the change the handler applies. A crash between the claim commit and the handler commit leaves the key claimed for work that never happened. Only a mediation that ends inside the process settles its claim. Commands whose handler joins an application transaction should claim through that same unit of work with a store that can see it. This store suits commands applied without one. A concurrent claim is answered in-flight rather than waiting, so the caller owns the retry.

## Related Docs

- [In-Process Idempotency](../concepts/idempotency.md)
- [PostgreSQL Schema Management](postgresql-schema-management.md)
- [SQLite Command Stores](commands-sqlite.md)
- [Marten Unit of Work, Idempotency, and Audit](commands-marten.md)
