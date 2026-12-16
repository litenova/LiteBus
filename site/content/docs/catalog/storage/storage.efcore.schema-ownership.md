# EF Core Schema Ownership

- **ID**: `storage.efcore.schema-ownership`
- **Name**: EF Core schema ownership
- **Maturity**: GA
- **Summary**: With EF Core storage, applications own all DDL through EF migrations. LiteBus supplies model configuration helpers but never runs migrations or ensures the schema at startup.

## What It Does

For inbox and outbox EF adapters:

1. Call `GetModelBuilderConfiguration()` from `InboxEntityFrameworkCoreModelExtensions` or `OutboxEntityFrameworkCoreModelExtensions` in `OnModelCreating`.
2. Align `EntityFrameworkCoreInboxStoreOptions` and `EntityFrameworkCoreOutboxStoreOptions` schema and table names with fluent configuration.
3. Generate and apply EF migrations as part of normal application deployment.

PostgreSQL schema initializers (`PostgreSql*SchemaInitializer`) are not registered for EF storage. Diagnostics `GetSchemaInfoAsync` reports the logical version 1 for both expected and recorded versions. EF stores read no migration state.

Column layouts mirror the PostgreSQL scripts: snake_case columns, the filtered idempotency index, the lease index, and the outbox topic index. The inbox model mirrors version 1 and the outbox model mirrors version 2, including the nullable `handler` column that carries the per-handler delivery target.

## Public Surface

### Consumer Contracts

| Type | Role |
| --- | --- |
| `InboxEntityFrameworkCoreModelExtensions.GetModelBuilderConfiguration` | Inbox entity, indexes, column types |
| `OutboxEntityFrameworkCoreModelExtensions.GetModelBuilderConfiguration` | Outbox entity, indexes, column types |
| `InboxMessageEntity` / `OutboxMessageEntity` | Mapped persistence entities |
| `EfCoreRelationalModelColumnTypes` | JSON column types for each provider |
| `EntityFrameworkCoreInboxStoreOptions` / `EntityFrameworkCoreOutboxStoreOptions` | Schema and table naming |
| `IInboxDbContext` / `IOutboxDbContext` | DbContext marker interfaces |

### Invocation

| Step | Owner |
| --- | --- |
| `OnModelCreating` + model extensions | Application `DbContext` |
| `dotnet ef migrations add` / deploy | Application CI/CD |
| `GetSchemaInfoAsync` | LiteBus diagnostics store at runtime |

### Registration

- EF storage modules do not register schema startup tasks or `EnsureCreated`.
- Model extensions are called once during application model building, not at LiteBus module build.

### Configuration

| Option surface | Purpose |
| --- | --- |
| `EntityFrameworkCoreInboxStoreOptions.SchemaName` / `TableName` | Must match fluent configuration |
| `EntityFrameworkCoreOutboxStoreOptions.SchemaName` / `TableName` | Must match fluent configuration |
| Provider hint on `GetModelBuilderConfiguration` | Payload column types: `TEXT` (PostgreSQL), `nvarchar(max)` (SQL Server), `longtext` (MySQL), `TEXT` (SQLite). Trace context column types: `jsonb` (PostgreSQL), `nvarchar(max)` (SQL Server), `json` (MySQL), `TEXT` (SQLite) |

### Extension Points

- Applications own all migration files and deployment order.
- Custom column names require aligned options and fluent overrides. This is not recommended because it breaks contract tests.

## Packages

| Package | Role |
| --- | --- |
| `LiteBus.Inbox.Storage.EntityFrameworkCore` | Inbox model extensions |
| `LiteBus.Outbox.Storage.EntityFrameworkCore` | Outbox model extensions |
| `LiteBus.Storage.EntityFrameworkCore` | Shared column type helpers |

## Requires

- An EF Core migrations pipeline in the application
- Options that match between LiteBus registration and `OnModelCreating`

## Invariants

- A mismatch between options and fluent config causes runtime query failures. EF stores register no schema probe, so diagnostics does not report the mismatch.
- LiteBus never calls `Database.Migrate()` or `EnsureCreated()`.

## Non-Goals

- Rendering EF migrations from a LiteBus CLI
- Automatic sync from PostgreSQL embedded SQL to the EF model
- A shared metadata table `litebus_schema_versions` on EF (PostgreSQL Npgsql path only)

## Observability

| Signal | Source | Notes |
| --- | --- | --- |
| `GetSchemaInfoAsync` | `IInboxDiagnosticsStore` / `IOutboxDiagnosticsStore` | Reports logical store version 1 with the configured object names. The physical column layout still mirrors the PostgreSQL version (outbox version 2 with `handler`) |
| `litebus.inbox.queue.depth` / `litebus.outbox.queue.depth` | `LiteBusInboxTelemetry` / `LiteBusOutboxTelemetry` | Requires a matching schema. Query failures prevent meaningful counts |
| Application migration logs | Host deployment | The actual DDL state. LiteBus does not emit migration events |

No schema-specific OpenTelemetry instruments ship for EF ownership.

## Related Docs

- [Inbox Entity Framework Core storage](../../integrations/inbox-ef-core-storage.md)
- [Outbox Entity Framework Core storage](../../integrations/outbox-ef-core-storage.md)
- [PostgreSQL schema management: EF section](../../integrations/postgresql-schema-management.md)

## Test Coverage

### `LiteBus.Storage.UnitTests`

- `InboxEntityFrameworkCoreModelTests` covers version 1 column mapping, the tenant-scoped idempotency index, PostgreSQL canonical defaults, custom schema and table names, `jsonb` trace context with a provider hint, and provider-neutral trace context by default.
- `OutboxEntityFrameworkCoreModelTests` covers version 1 column mapping, entity column mapping, and `jsonb` trace context with a provider hint.

### `LiteBus.Storage.IntegrationTests` (`EntityFrameworkCore/`)

- `EfCoreInboxStorePostgreSqlContractTests` inherits `InboxStoreContractTests` against a migrated PostgreSQL EF store, proving the model matches the version 1 expectations.
- `EfCoreOutboxStorePostgreSqlContractTests` inherits `OutboxStoreContractTests` against a migrated PostgreSQL EF store, proving the model matches the outbox expectations.

Untested: a LiteBus CLI that generates EF migrations from embedded PostgreSQL SQL, and automatic sync from the PostgreSQL scripts to the EF model when scripts change. Out of scope: LiteBus calling `Database.Migrate()` or `EnsureCreated()`, a shared `litebus_schema_versions` metadata table on the EF path, and rendering EF migrations inside NuGet packages.
