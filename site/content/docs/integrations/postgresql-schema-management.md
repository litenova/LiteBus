# PostgreSQL Schema Management

The PostgreSQL inbox and outbox stores need a small, stable set of tables and indexes. This page explains how those objects are created and validated, and how to choose between explicit bootstrap, default host bootstrap, and migration-owned SQL files without tying LiteBus to a migration framework. It assumes you have set up a store from [Reliable Messaging](../reliable-messaging/README.md).

> **This page is for** developers who own PostgreSQL schema for inbox or outbox stores.

## Two Different Version Concepts

LiteBus uses two independent version numbers. Mixing them up is a common source of confusion.

| Version | Stored where | What it versions | Who changes it |
| --- | --- | --- | --- |
| **Contract version** | Each inbox/outbox row (`contract_version`) | JSON payload shape for one message type | Your application when you register `Contracts.Register<T>(name, version: 2)` |
| **Table schema version** | `litebus_schema_versions` metadata table | Physical columns and indexes for the store table | LiteBus when you call `EnsureAsync` or run published create and upgrade scripts |

Contract version is per message type. Table schema version is per physical store table.

## Packages

| Package | Role |
| --- | --- |
| `LiteBus.Storage.PostgreSql` | Shared SQL templates, identifier quoting, schema version metadata, advisory locks, logging hook, drift exceptions |
| `LiteBus.Inbox.Storage.PostgreSql` | Inbox store, `PostgreSqlInboxSchema` helper, inbox SQL files, optional `PostgreSqlInboxSchemaInitializer` |
| `LiteBus.Outbox.Storage.PostgreSql` | Outbox store, `PostgreSqlOutboxSchema` helper, outbox SQL files, optional `PostgreSqlOutboxSchemaInitializer` |
| `LiteBus.Saga.Storage.PostgreSql` | Saga store, `PostgreSqlSagaSchema` helper, and saga SQL files |

`LiteBus.Storage.PostgreSql` depends only on `Npgsql`.

## Canonical SQL Files (Recommended for Production)

LiteBus ships the DDL as plain `.sql` files. The runtime loads them as **embedded resources** inside the DLL (so `EnsureAsync` and `GetCreateScript` work from NuGet). The same files are also included as **loose files in the NuGet package** under `sql/` for copy-paste into migration tools.

### Copy from the Installed NuGet Package

After `dotnet add package LiteBus.Inbox.Storage.PostgreSql`, open the package folder in your NuGet cache:

```text
~/.nuget/packages/LiteBus.inbox.storage.postgresql/{version}/sql/inbox/v1/create.sql
~/.nuget/packages/LiteBus.inbox.storage.postgresql/{version}/sql/inbox/v1/ensure_indexes.sql
```

Shared metadata scripts ship in `LiteBus.Storage.PostgreSql`:

```text
~/.nuget/packages/LiteBus.storage.postgresql/{version}/sql/metadata/create.sql
```

On Windows the root is typically `%USERPROFILE%\.nuget\packages\`.

### Copy from the GitHub Repository

You can also copy from the LiteBus source tree, which holds the same file contents as the NuGet package:

| File | Purpose |
| --- | --- |
| `src/LiteBus.Storage.PostgreSql/Sql/metadata/create.sql` | Creates `litebus_schema_versions` |
| `src/LiteBus.Inbox.Storage.PostgreSql/Sql/inbox/v1/create.sql` | Creates the current inbox table and indexes for a new installation |
| `src/LiteBus.Inbox.Storage.PostgreSql/Sql/inbox/v1/ensure_indexes.sql` | Re-applies inbox indexes idempotently |
| `src/LiteBus.Outbox.Storage.PostgreSql/Sql/outbox/v1/create.sql` | Creates the version 1 outbox table, indexes, and notify trigger (shipped shape without the handler column, kept for existing databases) |
| `src/LiteBus.Outbox.Storage.PostgreSql/Sql/outbox/v1/ensure_indexes.sql` | Re-applies outbox indexes idempotently |
| `src/LiteBus.Outbox.Storage.PostgreSql/Sql/outbox/v2/create.sql` | Creates the current outbox table and indexes for a new installation |
| `src/LiteBus.Outbox.Storage.PostgreSql/Sql/outbox/v2/upgrade.sql` | Upgrades a version 1 outbox table to version 2 |
| `src/LiteBus.Saga.Storage.PostgreSql/Sql/saga/v2/create.sql` | Creates the current (version 2) saga table and indexes for a new installation, including the lifecycle state columns |
| `src/LiteBus.Saga.Storage.PostgreSql/Sql/saga/v2/ensure_indexes.sql` | Re-applies saga indexes idempotently, including the lifecycle state index |
| `src/LiteBus.Saga.Storage.PostgreSql/Sql/saga/v2/upgrade.sql` | Upgrades a version 1 saga table to version 2 (backfills `status` from `is_completed`, then drops that column) |
| `src/LiteBus.Saga.Storage.PostgreSql/Sql/saga/v1/create.sql` | Previous version 1 saga table shape, kept for existing databases; upgrade it with `v2/upgrade.sql` |

Discover files from code as well:

```csharp
PostgreSqlSchemaSqlPaths.Files              // shared metadata SQL
PostgreSqlInboxSchema.SqlFiles              // inbox SQL catalog
PostgreSqlOutboxSchema.SqlFiles             // outbox SQL catalog
PostgreSqlSagaSchema.SqlFiles               // saga SQL catalog

// Repository path constants:
PostgreSqlInboxSchemaSqlPaths.V1Create      // src/LiteBus.Inbox.Storage.PostgreSql/Sql/inbox/v1/create.sql
PostgreSqlOutboxSchemaSqlPaths.V2Create     // src/LiteBus.Outbox.Storage.PostgreSql/Sql/outbox/v2/create.sql
PostgreSqlOutboxSchemaSqlPaths.V2Upgrade    // src/LiteBus.Outbox.Storage.PostgreSql/Sql/outbox/v2/upgrade.sql
PostgreSqlSagaSchemaSqlPaths.V2Create         // src/LiteBus.Saga.Storage.PostgreSql/Sql/saga/v2/create.sql
PostgreSqlSagaSchemaSqlPaths.V2Upgrade        // src/LiteBus.Saga.Storage.PostgreSql/Sql/saga/v2/upgrade.sql
```

### Render Scripts in Code

When object names differ from LiteBus defaults, call `GetCreateScript` to render the embedded SQL templates with your options:

```csharp
var options = new PostgreSqlInboxStoreOptions
{
    SchemaName = "app",
    TableName = "litebus_inbox_messages"
};

var ddl = PostgreSqlInboxSchema.GetCreateScript(options);
File.WriteAllText("V001__litebus_inbox.sql", ddl);
```

Both approaches are valid. Copying the `.sql` files gives DBAs full control. Rendering with `GetCreateScript` avoids manual token replacement.

## Best Practices for External SQL Resources

LiteBus ships SQL as plain files that are compiled into the assembly and also copied into the NuGet package. Follow these practices when you own migrations or call schema helpers in production.

### Single Source of Truth

Edit the `.sql` files under each package's `Sql/` folder in the LiteBus repository. Do not maintain a forked copy with different DDL unless your DBAs require it. When you need custom object names, keep the canonical scripts and render them with `GetCreateScript` rather than hand-editing placeholders.

### Embedded vs Loose Files

| Location | When it is used | Best practice |
| --- | --- | --- |
| Embedded resource in the DLL | `EnsureAsync`, `GetCreateScript`, integration tests | Trust this at runtime. It always matches the package version you referenced. |
| Loose `sql/` folder in the NuGet package | DBA review, Flyway/Liquibase copy-paste | Copy verbatim into your migration repo and pin the LiteBus package version in release notes |
| GitHub `src/.../Sql/` tree | Documentation and PR review | Same content as the NuGet loose files for a given release tag |

Runtime code never reads loose files from disk. Deployments that omit the `sql/` folder from the published app still work because the embedded copy is always present.

### Token Replacement

Placeholders use the form `{{TokenName}}`. Prefer `GetCreateScript(options)` over manual search-and-replace so schema names, table names, and index names stay correctly quoted for PostgreSQL.

### Connection Configuration

| Approach | When to use |
| --- | --- |
| `UseDataSource(NpgsqlDataSource)` | Production applications that already build one shared data source for pooling, health checks, and tracing |
| `UseConnectionString(string)` | Samples, tests, and small services where the module should create and register the data source |

Ownership follows the overload. `UseConnectionString` creates a data source the module owns. Disposing the service provider disposes it and closes its pool, together with the dedicated LISTEN connection of a `UseListenNotify` work signal. `UseDataSource` leaves ownership with the application. The provider never disposes a data source it was given, so dispose it where you created it. `PostgreSqlDataSourceOwnershipTests` covers both behaviors with Microsoft.Extensions.DependencyInjection. Autofac disposes the same registrations when its container is disposed.

When inbox and outbox share one database, build a single `NpgsqlDataSource` and pass it to both stores with `UseDataSource`. Calling `UseConnectionString` on both stores creates two pools against the same server.

```csharp
var dataSource = NpgsqlDataSource.Create(configuration.GetConnectionString("OrdersDb")!);

builder.AddInbox(inbox =>
    inbox.UsePostgreSqlStorage(p => p.UseDataSource(dataSource)));

builder.AddOutbox(outbox =>
    outbox.UsePostgreSqlStorage(p => p.UseDataSource(dataSource)));
```

### Current Schema Contract

Inbox uses schema version 1, and outbox and saga use schema version 2. Each current create script contains the complete table shape for a new installation.

`EnsureAsync` creates a missing table, validates its columns and types, and records the current version. When a table matches an older known version with a shipped upgrade script, `EnsureAsync` applies each upgrade in order before validating. An incompatible existing table fails validation. Historical replacement and data-copy procedures remain in the [Migration Guide](../migration/v6.md).

### Do Not Edit Embedded Resource Names Casually

If you contribute to LiteBus, keep SQL paths stable. The loader resolves `{AssemblyName}.Sql.{path.with.dots}.sql`. Renaming folders without updating `EmbeddedResource` items breaks runtime schema creation.

### Placeholder Tokens

| Token | Example rendered value | Used in |
| --- | --- | --- |
| `{{QuotedSchemaName}}` | `"app"` | Store table create scripts |
| `{{QualifiedTableName}}` | `"app"."litebus_inbox_messages"` | Store DDL and index scripts |
| `{{QuotedMetadataSchemaName}}` | `"app"` | Metadata table create |
| `{{QualifiedMetadataTableName}}` | `"app"."litebus_schema_versions"` | Metadata DDL |
| `{{IdempotencyIndexName}}` | quoted index name | Inbox only |
| `{{LeaseIndexName}}` | quoted index name | Inbox and outbox |
| `{{TopicIndexName}}` | quoted index name | Outbox only |

## Three Ownership Models

Pick one model per environment. You can use different models in development and production.

### 1. Migration-Owned (Recommended for Production)

Your team owns schema timing. Copy the canonical `.sql` files or rendered output from `GetCreateScript`.

`EnsureSchemaCreationOnStartup` defaults to `true`, so migration-owned deployments must set it to `false` explicitly and keep `ValidateSchemaCreationOnStartup` (`true`) so startup validates instead of creating:

```csharp
postgres.UseOptions(new PostgreSqlInboxStoreOptions
{
    EnsureSchemaCreationOnStartup = false
});
```

Run validation in deploy checks if you want a fail-fast guard:

```csharp
await PostgreSqlInboxSchema.ValidateAsync(dataSource, options, cancellationToken);
```

### 2. Explicit Bootstrap

Call `EnsureAsync` from application startup, a one-shot deploy job, or integration test setup. The call is idempotent.

```csharp
await PostgreSqlInboxSchema.EnsureAsync(dataSource, options, cancellationToken);
await PostgreSqlOutboxSchema.EnsureAsync(dataSource, options, cancellationToken);
```

Use this for internal services, prototypes, and test environments where a migration pipeline is overhead.

### 3. Host Schema Creation (Default)

`UsePostgreSqlStorage` registers `PostgreSqlInboxSchemaInitializer` as `IStartupTask` whenever `EnableSchemaInitialization` is enabled, which is the default. `EnsureSchemaCreationOnStartup` also defaults to `true`, so a plain registration creates schema when the generic host starts:

```csharp
services.AddLiteBus(builder =>
{
    builder.AddInbox(inbox =>
    {
        inbox.Contracts.Register<MyCommand>("my.command", 1);
        inbox.UsePostgreSqlStorage(postgres =>
        {
            postgres.UseDataSource(dataSource);
        });
        inbox.UseInProcessDispatch();
        inbox.EnableInboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
    });
});
```

Calling `EnsureSchemaCreationOnStartup()` on the nested builder restates the default. When `EnsureSchemaCreationOnStartup` is `false`, the initializer skips `EnsureAsync` but still runs `ValidateAsync` when `ValidateSchemaCreationOnStartup` is `true`. Use `postgres.DisableSchemaInitialization()` when you do not want the hosted initializer at all.

## Configuration Options

Both inbox and outbox share the same option shape through `PostgreSqlSchemaStoreOptions`.

| Option | Default | Purpose |
| --- | --- | --- |
| `SchemaName` | `public` | PostgreSQL schema for the store table |
| `TableName` | `litebus_inbox_messages` / `litebus_outbox_messages` | Store table name |
| `MetadataSchemaName` | `public` | Schema for the version metadata table |
| `MetadataTableName` | `litebus_schema_versions` | Version metadata table name |
| `EnsureSchemaCreationOnStartup` | `true` | Run `EnsureAsync` inside `PostgreSql*SchemaInitializer` when the host starts. Migration-owned deployments must set this to `false`. |
| `ValidateSchemaCreationOnStartup` | `true` | Run `ValidateAsync` in the initializer when enabled, including validate-only when ensure is `false` |
| `ValidateIndexesOnStartup` | `true` | When validation runs, also verify required store indexes exist |
| `UseListenNotify` | `false` | Listen for PostgreSQL `NOTIFY` work signals with polling as a fallback. Enable it only through `UseOptions`; see below. |
| `Logger` | `null` | Optional `IPostgreSqlSchemaLogger` for schema operations |

When `ValidateSchemaCreationOnStartup` is `true`, the initializer runs `ValidateAsync` even if `EnsureSchemaCreationOnStartup` is `false` (validate-only startup). When both are enabled, ensure runs first, then validation.

This example uses custom object names and logging:

```csharp
postgres.UseOptions(new PostgreSqlInboxStoreOptions
{
    SchemaName = "messaging",
    TableName = "app_inbox",
    MetadataSchemaName = "messaging",
    MetadataTableName = "litebus_schema_versions",
    Logger = new ConsolePostgreSqlSchemaLogger()
});
```

Use the same option instance for the store registration and schema helpers so table names stay aligned.

## Listen/Notify Work Signal

By default the processors poll the store on `PollInterval`. `UseListenNotify` switches the work signal to PostgreSQL `LISTEN`/`NOTIFY`. An `AFTER INSERT` trigger notifies the store channel, and the processor wakes immediately instead of waiting out the poll interval. Polling remains as a fallback. The wait still returns when the poll interval elapses, and disposal falls back to the polling delay.

There is no builder method for this setting. Enable it through `UseOptions` on the nested storage builder:

```csharp
postgres.UseOptions(new PostgreSqlInboxStoreOptions
{
    UseListenNotify = true
});
```

The `NOTIFY` trigger is installed unconditionally by the canonical `create.sql` scripts, so enabling the listener later requires no schema change. The listener holds one dedicated connection per store outside the pool. Connection poolers that reassign the connection between statements (transaction pooling) break the subscription, so use session pooling or leave `UseListenNotify` disabled behind such a pooler.

When the listener connection breaks, the loop reconnects with a 1-second backoff and keeps polling on the poll interval meanwhile.

## Logging

`LiteBus.Storage.PostgreSql` exposes `IPostgreSqlSchemaLogger` without taking a dependency on Microsoft logging packages. Assign an implementation through `PostgreSqlSchemaStoreOptions.Logger`.

Schema operations log at these points:

- Starting and completing `EnsureAsync`
- Advisory lock acquired or waiting on another session
- Creating current-version objects for a new table
- Applying upgrade scripts to an older table
- Rejecting an incompatible table shape
- Recording metadata version rows
- Validation success or `PostgreSqlSchemaDriftException` details

The following adapter logs to the console for local development:

```csharp
public sealed class ConsolePostgreSqlSchemaLogger : IPostgreSqlSchemaLogger
{
    public void Log(PostgreSqlSchemaLogLevel level, string message, Exception? exception = null)
    {
        Console.WriteLine($"[{level}] {message}");
        if (exception is not null)
        {
            Console.WriteLine(exception);
        }
    }
}
```

Hosting applications can bridge `IPostgreSqlSchemaLogger` to `ILogger<T>` in the hosting package without changing `LiteBus.Storage.PostgreSql` dependencies.

## Schema Version Metadata

LiteBus records applied table schema versions in `litebus_schema_versions`:

| Column | Purpose |
| --- | --- |
| `component` | `inbox`, `outbox`, or `saga` |
| `schema_name` | Store table schema |
| `table_name` | Store table name |
| `version` | Applied table schema version |
| `applied_at` | UTC timestamp of the recorded schema version |

The primary key is `(component, schema_name, table_name)`.

One metadata table serves all LiteBus store tables in the database. Each inbox or outbox table you configure gets its own row.

## Current Schema Versions

| Component | Version | Notes |
| --- | --- | --- |
| Inbox | **1** | Opaque payload text and lease fencing |
| Outbox | **2** | Adds the nullable `handler` column |
| Saga | **2** | Adds the lifecycle state columns `status` and `status_reason` (backfilled from the version 1 `is_completed` flag, which the upgrade drops) |

The version constants are `PostgreSqlInboxSchema.CurrentSchemaVersion`, `PostgreSqlOutboxSchema.CurrentSchemaVersion`, and `PostgreSqlSagaSchema.CurrentSchemaVersion`.

The schema validator checks required columns, payload and fencing column types, indexes, and version metadata. For example, an inbox table with `payload jsonb` fails version 1 validation because the current contract requires opaque payload text.

### Ensure and Validate Index Behavior

`EnsureAsync` runs the idempotent `ensure_indexes` script after creating the table, so required indexes exist. `ValidateAsync` checks that the table exists, required columns for `CurrentSchemaVersion` are present, required column types match, required indexes exist, and metadata or inferred column shape matches the current version.

## Schema Upgrades

A component whose table shape grows ships one upgrade script per version step. Two upgrades are currently shipped. Outbox version 1 to version 2 adds the nullable `handler` column (`src/LiteBus.Outbox.Storage.PostgreSql/Sql/outbox/v2/upgrade.sql`). Saga version 1 to version 2 adds `status` and `status_reason`, backfills `status` from the version 1 `is_completed` flag, and then drops `is_completed` (`src/LiteBus.Saga.Storage.PostgreSql/Sql/saga/v2/upgrade.sql`), so the completed lifecycle state is the only stored completion fact. The outbox upgrade is additive only. The saga upgrade is the one exception to additive-only upgrades, because it drops `is_completed` after the backfill.

When schema initialization is enabled (`EnsureSchemaCreationOnStartup`, the default), `EnsureAsync` infers the table version from its columns. When the inferred version is lower than the current version but matches a known older version with a complete upgrade path, `EnsureAsync` runs each upgrade script in order under the same advisory lock as table creation, records the new version in `litebus_schema_versions`, and logs each step at Information. Index ensure and column validation then run against the upgraded table.

When initialization is disabled, migration-owned deployments apply the upgrade by hand. Copy the shipped `upgrade.sql` for each pending step into the migration pipeline in version order, replacing the `{{QualifiedTableName}}` placeholder with the quoted table name, and let the validate-only startup (`ValidateAsync`) confirm the result. A `ValidateAsync` run against a table with a pending upgrade fails with `PostgreSqlSchemaDriftException` whose details name the version found, the version required, and the upgrade script path to run.

A table whose columns match no known version still fails as an incompatible shape. LiteBus does not mutate it automatically, and the drift details say to drain and replace the table or run a reviewed application-owned data migration. Outside a shipped upgrade script for a known version step, destructive changes (drops, renames, narrowing type changes) never run automatically. The shipped saga version 1 to version 2 upgrade is the exception: it drops `is_completed` after backfilling `status`. See Schema Evolution Policy.

## Store Table Columns

Store tables carry the envelope fields plus forensic columns for operators. Processors use `status`, `visible_after`, `lease_expires_at`, and `lease_generation`. Operators query `last_error`, `error_type`, `last_lease_owner`, and the forensic timestamps.

### Inbox Columns

| Column | Type | Role |
| --- | --- | --- |
| `message_id` | `uuid`, primary key | Application-assigned message identifier |
| `contract_name` | `text`, not null | Stable message contract name |
| `contract_version` | `integer`, not null | Contract version stored with the payload |
| `payload` | `text`, not null | Opaque JSON payload |
| `created_at` | `timestamptz`, not null | Accept timestamp |
| `visible_after` | `timestamptz`, null | Retry visibility timestamp |
| `attempt_count` | `integer`, not null | Attempts charged against the row |
| `status` | `integer`, not null | Lifecycle status |
| `idempotency_key` | `text`, null | Deduplication key scoped per `tenant_id` |
| `lease_owner` | `text`, null | Current lease owner |
| `lease_expires_at` | `timestamptz`, null | Current lease expiry |
| `last_error` | `text`, null | Last failure message |
| `correlation_id` | `text`, null | Correlation identifier |
| `causation_id` | `text`, null | Causation identifier |
| `tenant_id` | `text`, null | Tenant scope |
| `trace_context` | `jsonb`, null | Distributed trace payload |
| `completed_at` | `timestamptz`, null | When the row reached terminal state |
| `last_attempted_at` | `timestamptz`, null | When the last attempt ran |
| `first_failed_at` | `timestamptz`, null | When the first failure was recorded |
| `dead_lettered_at` | `timestamptz`, null | When the row was dead-lettered |
| `last_lease_owner` | `text`, null | Owner of the most recent expired or completed lease |
| `error_type` | `text`, null | Exception type full name (or type name) from the last failure |
| `lease_generation` | `bigint`, not null, default `0` | Fencing counter incremented on each lease |

### Outbox Columns

The outbox table mirrors the inbox shape with three differences: `topic` and `handler` routing hints and `published_at` in place of `completed_at`.

| Column | Type | Role |
| --- | --- | --- |
| `message_id` | `uuid`, primary key | Application-assigned message identifier |
| `contract_name` | `text`, not null | Stable message contract name |
| `contract_version` | `integer`, not null | Contract version stored with the payload |
| `payload` | `text`, not null | Opaque JSON payload |
| `topic` | `text`, null | Routing hint for external dispatchers |
| `handler` | `text`, null | Full name of the single addressed handler for per-handler delivery, or null for broadcast (added in version 2) |
| `created_at` | `timestamptz`, not null | Enqueue timestamp |
| `visible_after` | `timestamptz`, null | Retry visibility timestamp |
| `status` | `integer`, not null | Lifecycle status |
| `attempt_count` | `integer`, not null | Attempts charged against the row |
| `lease_owner` | `text`, null | Current lease owner |
| `lease_expires_at` | `timestamptz`, null | Current lease expiry |
| `last_error` | `text`, null | Last failure message |
| `correlation_id` | `text`, null | Correlation identifier |
| `causation_id` | `text`, null | Causation identifier |
| `tenant_id` | `text`, null | Tenant scope |
| `idempotency_key` | `text`, null | Deduplication key scoped per `tenant_id` |
| `trace_context` | `jsonb`, null | Distributed trace payload |
| `published_at` | `timestamptz`, null | When the row reached terminal state |
| `last_attempted_at` | `timestamptz`, null | When the last attempt ran |
| `first_failed_at` | `timestamptz`, null | When the first failure was recorded |
| `dead_lettered_at` | `timestamptz`, null | When the row was dead-lettered |
| `last_lease_owner` | `text`, null | Owner of the most recent expired or completed lease |
| `error_type` | `text`, null | Exception type full name (or type name) from the last failure |
| `lease_generation` | `bigint`, not null, default `0` | Fencing counter incremented on each lease |

## API Reference

### Create and Validate

| Method | Purpose |
| --- | --- |
| `GetCreateScript(options)` | Full rendered DDL for a new current-version table, metadata table, indexes, and notify trigger |
| `EnsureAsync(dataSource, options, ct)` | Create a missing table, apply pending upgrades to an older table, or validate a table with the current shape, then record metadata idempotently |
| `ValidateAsync(dataSource, options, ct)` | Fail fast when the physical table, indexes, or metadata does not match the library |
| `SqlFiles` | Catalog of repository SQL file paths and descriptions |

### Exceptions

`ValidateAsync` and startup validation throw `PostgreSqlSchemaDriftException`. It includes:

- `Component` (`inbox` / `outbox` / `saga`)
- `SchemaName`, `TableName`
- `ExpectedVersion`, `ActualVersion`
- `Details` (missing columns, missing table, version mismatch)

Treat this as a deployment blocker. Do not catch and ignore it in production startup.

## Multi-Instance and Microservice Safety

`EnsureAsync` is safe when many pods or services start at the same time.

1. **Initial create** uses `CREATE ... IF NOT EXISTS` for schemas, tables, and indexes.
2. **Advisory locks** ensure one connection creates the schema at a time per store table. Other instances wait until the table reaches the expected version or the wait timeout elapses.

The lock key format is `litebus:{component}:{schema}:{table}`.

Waiting instances poll the metadata table and physical column shape. They do not fail merely because another instance holds the lock.

### Pod and Deploy Job Operations

| Operation | Safe from all pods | Recommended pattern |
| --- | --- | --- |
| First-time `EnsureAsync` | Yes | Host schema creation or startup call |
| `ValidateAsync` | Yes | Deploy check or startup when `ValidateSchemaCreationOnStartup = true` |

## Existing Tables

LiteBus does not mutate an incompatible table automatically. When a table matches an older known version with a shipped upgrade script, `EnsureAsync` applies the upgrade. See Schema Upgrades. `ValidateAsync` reports the missing or mismatched columns, types, indexes, and metadata. Use the [Migration Guide](../migration/v6.md) when an existing database uses a historical LiteBus table shape.

## Registration Order with Background Services

Register storage and dispatchers before processor modules so dependencies resolve during module build:

```csharp
builder.AddInbox(inbox =>
{
    inbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
    inbox.UseInProcessDispatch();
    inbox.EnableInboxProcessor();
});

builder.AddOutbox(outbox =>
{
    outbox.UsePostgreSqlStorage(pg => pg.UseDataSource(dataSource));
    outbox.UseInProcessDispatch();
    outbox.EnableOutboxProcessor();
});
```

Schema initializers implement `IStartupTask` and run sequentially before processor loops. Register storage modules before inbox or outbox modules so schema creation and validation complete first. See [Hosted services](../architecture/hosted-services.md).

## Entity Framework Core Storage

LiteBus ships EF Core inbox and outbox stores for applications that already use `DbContext` and migrations. EF applications own all DDL. LiteBus does not register `PostgreSql*SchemaInitializer` for EF storage.

| Topic | PostgreSQL Npgsql store | EF Core store |
| --- | --- | --- |
| Schema ownership | Migration-owned SQL, `EnsureAsync`, or host bootstrap | Application EF migrations |
| Default table | `public.litebus_inbox_messages` / `public.litebus_outbox_messages` | Same defaults via `EntityFrameworkCoreInboxStoreOptions` / `EntityFrameworkCoreOutboxStoreOptions` |
| Column mapping | Canonical `.sql` files | `GetModelBuilderConfiguration()` on `InboxMessageEntity` / `OutboxMessageEntity` |
| Table schema version | Inbox **1** / outbox **2** | Generate the complete current model, including `lease_generation bigint NOT NULL DEFAULT 0` |

The built-in EF fluent configuration maps the same snake_case column names as the PostgreSQL scripts. Pass `EfCoreStorageProvider.PostgreSql` to `GetModelBuilderConfiguration()` to map opaque `payload` text and optional `trace_context` as `jsonb` on PostgreSQL. Other providers keep payload text and select their trace metadata type (see [Inbox Entity Framework Core Storage](inbox-ef-core-storage.md)).

When using EF Core storage, pass the same `SchemaName` and `TableName` to `EntityFrameworkCoreInboxStoreOptions` / `EntityFrameworkCoreOutboxStoreOptions` and to `GetModelBuilderConfiguration()` so lease SQL and migrations target the same table.

See [Inbox Entity Framework Core Storage](inbox-ef-core-storage.md) and [Outbox Entity Framework Core Storage](outbox-ef-core-storage.md).

## Manual Deploy Job Example

Use this pattern when the team wants automatic DDL without running it from every pod:

```csharp
var dataSource = NpgsqlDataSource.Create(connectionString);

await PostgreSqlInboxSchema.EnsureAsync(dataSource, inboxOptions);
await PostgreSqlOutboxSchema.EnsureAsync(dataSource, outboxOptions);

await PostgreSqlInboxSchema.ValidateAsync(dataSource, inboxOptions);
await PostgreSqlOutboxSchema.ValidateAsync(dataSource, outboxOptions);

Console.WriteLine("LiteBus PostgreSQL schema is ready.");
```

Run this once per deployment before rolling out application pods with `EnsureSchemaCreationOnStartup = false`.

## Flyway / Liquibase Workflow

1. Copy the `.sql` files from `PostgreSqlInboxSchema.SqlFiles` / `PostgreSqlOutboxSchema.SqlFiles` into your migration repository, or generate rendered scripts with `GetCreateScript`.
2. Record the LiteBus release and component schema version in your internal runbook.
3. Call `ValidateAsync` from a smoke test after migration.

Prefer copying the shipped `.sql` files verbatim. Edit only when DBAs require renames, tablespaces, or ownership clauses.

## Custom Stores

If you implement `IInboxStore` / `IOutboxStore` and your own storage, you own the schema entirely. LiteBus does not require the metadata table or `trace_context` column for custom stores. Match the envelope fields your implementation reads and writes.

## Schema Evolution Policy

A package that changes the physical contract must document its source version, target version, and deployment procedure. Do not infer a migration path from development-branch SQL history.

Outside a shipped upgrade script for a known version step, LiteBus will not automatically run destructive changes such as drops, renames, or narrowing type changes from application pods. The shipped saga version 1 to version 2 upgrade drops `is_completed` after backfilling `status`.

## Related Docs

- [Inbox](../reliable-messaging/inbox.md)
- [Outbox](../reliable-messaging/outbox.md)
- [Hosted services](../architecture/hosted-services.md)
- [Dependency Graph](../architecture/dependency-graph.md)
- [Migration](../migration/README.md)

## Next

Read [Hosted services](../architecture/hosted-services.md) to run the background workers that drain these tables.
