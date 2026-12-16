# SQLite Shared Infrastructure

- **ID**: `storage.sqlite.shared-infra`
- **Package**: `LiteBus.Storage.Sqlite` (technology adapter)
- **Summary**: Shared primitives that the native SQLite inbox, outbox, auditing, commands, and recurring adapters use for connection management, schema lifecycle, ambient transactions, work signaling, and constraint refusal classification.

## Main Contracts and Methods

| Contract or type | Core methods or behavior |
| --- | --- |
| `LiteBusBuilderSqliteDefaultsExtensions.UseSqliteDefaults` | Four overloads: `Action<SqliteStorageDefaultsBuilder> configure`, `string connectionString` with optional configure callback, `SqliteConnectionFactory connectionFactory` with optional configure callback, and `SqliteConnection connection` with optional configure callback |
| `SqliteStorageDefaults` and `SqliteStorageDefaultsBuilder` | Shared defaults every SQLite storage bridge without its own connection builds from; builder methods `UseConnectionFactory`, `UseConnectionString`, `UseConnection`, `UseConnectionOptions`, and `DisableSchemaInitialization` |
| `SqliteConnectionFactory` | Opens leased connections with the configured pragmas; a borrowed caller-owned connection is not owned by the factory |
| `SqliteWorkSignal` | `IProcessorWorkSignal` implementation that wakes processors when a native SQLite store commits rows |
| `SqliteAmbientTransaction` and `SqliteAmbientTransactionScope` | Ambient transaction pushed by units of work; the scope carries the database key so a store enlists only when the ambient transaction belongs to its database |
| `SqliteConstraintRefusalClassifier` | `IFaultRefusalClassifier` that turns SQLite constraint failures into refusal values |
| `SqliteSchemaManager`, `SqliteSchemaInspector`, and `SqliteSchemaVersionStore` | Schema creation, validation, and version records in the `litebus_schema_versions` metadata table (internal schema helpers) |
| `SqliteIdentifier` | Deterministic quoting and naming for SQLite identifiers |

## SQLite Behavior

- Register the shared defaults at the root composition boundary with `liteBus.UseSqliteDefaults(connectionString)` or one of the other overloads. Every native SQLite bridge without its own connection factory or connection string falls back to these defaults.
- `SqliteStorageDefaultsBuilder.DisableSchemaInitialization()` leaves schema creation to a migration pipeline for every bridge that builds from the defaults.
- Native SQLite writes open `BEGIN IMMEDIATE` transactions, which serialize writers on one database file. Reads and leases follow the same file locking rules.
- A store joins the ambient transaction only when `SqliteAmbientTransaction.Current` matches the store database key, so one unit of work cannot silently commit rows into a different database file.
- Schema components ship at version 1. `EnsureSchemaCreationOnStartup` registers the schema initializer as a startup task on each adapter; validation compares required columns and the recorded version from `litebus_schema_versions`.

## Concurrency Model

- One writer at a time per database file. Concurrent writers contend on the SQLite write lock and retry through the shared retry executor where the adapter configures it.
- WAL journal mode is available through `SqlitePragmaOptions` and `SqliteJournalMode` for readers that must not block the writer.

## Observability

- No meter is emitted directly by `LiteBus.Storage.Sqlite`. The inbox and outbox axis telemetry meters expose the queue depth gauges.
- The shared package registers no schema probe of its own. Each native SQLite adapter registers its component probe (for example `inbox.sqlite.schema` and `outbox.sqlite.schema`).
- Schema drift raises `SqliteSchemaDriftException`, which the adapter schema checks then surface.

## Test Coverage

### `LiteBus.Storage.UnitTests`

- `SqliteStorageDefaultsTests` covers the shared defaults registration and builder paths.
- `SqliteWorkSignalTests` covers processor wake-up from committed rows.
- `SqliteSchemaManagerTests` covers schema creation, validation, and drift reporting.
- `SqliteConnectionFactoryTests` covers owned and borrowed connection handling.
- `SqliteConstraintRefusalClassifierTests` covers constraint failure classification.
- `SqliteAmbientTransactionalResolutionTests` covers ambient transaction matching by database key.

### `LiteBus.Storage.IntegrationTests` (`Sqlite/`)

- Adapter contract suites under `Sqlite/Inbox`, `Sqlite/Outbox`, `Sqlite/Auditing`, `Sqlite/Commands`, and `Sqlite/Recurring` prove the shared infrastructure through each feature bridge.

## Related Docs

- [storage.inbox.adapter.sqlite](storage.inbox.adapter.sqlite.md)
- [storage.outbox.adapter.sqlite](storage.outbox.adapter.sqlite.md)
- [storage.auditing.adapter.sqlite](storage.auditing.adapter.sqlite.md)
- [storage.postgresql.shared-infra](storage.postgresql.shared-infra.md)
