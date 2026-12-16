# EF Core SQLite Unit of Work

- **ID**: `storage.efcore.sqlite-unit-of-work`
- **Package**: `LiteBus.Storage.EntityFrameworkCore.Sqlite` (technology adapter)
- **Shared dependency**: `LiteBus.Storage.Sqlite` (technology adapter) and `LiteBus.Storage.EntityFrameworkCore` (technology adapter)
- **Summary**: `EfCoreSqliteUnitOfWork<TContext>` commits an EF Core `DbContext` and a native SQLite transaction in the same command unit of work, so EF Core writes and native SQLite store writes commit or roll back together.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IUnitOfWork` | `CommitAsync` |
| `IUnitOfWorkBoundary` | Transaction boundary for the command mediation |
| `ISqliteTransactionProvider` | `TryGetCurrent` for native SQLite stores that join the ambient transaction |

## SQLite Behavior

- Register with `commands.UseEfCoreSqliteUnitOfWork<TContext>()` inside `AddCommands`, where `TContext` derives from `DbContext`. The overloads take no arguments (shared defaults), a connection string with optional `SqlitePragmaOptions`, a `SqliteConnectionFactory`, or an `Action<EfCoreSqliteUnitOfWorkModuleBuilder>` configuration action:

```csharp
commands.UseEfCoreSqliteUnitOfWork<AppDbContext>(sqlite => sqlite.UseConnectionString("Data Source=app.db"));
```

- The builder (`EfCoreSqliteUnitOfWorkModuleBuilder`) selects the SQLite connection with `UseConnectionString(...)`, `UseConnectionFactory(SqliteConnectionFactory)`, `UseConnectionOptions(SqliteConnectionOptions)`, or `UseExistingConnection(...)`. Without its own connection, the module builds from the shared defaults registered by `UseSqliteDefaults(...)`.
- The unit of work requires the SQLite EF Core provider (`EfCoreRelationalProviderNames.Sqlite`) and fails composition when the context uses another provider.
- On commit, the unit of work pushes a `SqliteAmbientTransaction` carrying the connection factory database key. Native SQLite stores (inbox, outbox, audit, commands, recurring) enlist only when the ambient scope matches their own database key, and the transactional participant commits the EF Core and SQLite sides together.
- The ambient transaction borrows the connection and transaction the unit of work opened; disposing the unit of work does not dispose a borrowed connection owned by the caller.

## Concurrency Model

- SQLite serializes writers on one database file (`BEGIN IMMEDIATE`). The EF Core transaction and the native SQLite transaction commit under the same write lock, so domain rows and LiteBus rows cannot commit independently.

## Observability

- There is no diagnostic probe. The application owns EF migrations and the SQLite schema initializers run through the adapter modules that register them.

## Test Coverage

### `LiteBus.Storage.UnitTests` (`EntityFrameworkCore/Sqlite/`)

- `EfCoreSqliteUnitOfWorkTests` covers registering the unit of work, requiring the SQLite provider, and committing EF Core and native SQLite writes together.

## Related Docs

- [storage.sqlite.shared-infra](storage.sqlite.shared-infra.md)
- [storage.commands.adapter.efcore](storage.commands.adapter.efcore.md)
- [storage.commands.adapter.sqlite](storage.commands.adapter.sqlite.md)
- [storage.transactional.writes](storage.transactional.writes.md)
