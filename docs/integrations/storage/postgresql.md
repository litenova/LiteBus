# PostgreSQL Storage

PostgreSQL storage gives every LiteBus axis a shared, multi-host store on one database. You register one shared NpgsqlDataSource for production hosts, or one connection string per store for small services. The sections below cover registration, transactions, schema ownership, and validation.

Prerequisites: [Storage Adapters](README.md) and [Durable Messaging](../../durable-messaging/README.md).

## Why and When to Use

Use PostgreSQL when more than one host accepts orders, applies payments, or runs a recurring pass against the same database. A payment claimed on one host must be visible on every other host, and a crashed host must release its leased rows to a survivor without an operator clearing locks by hand. The direct Npgsql stores serve that shape with row leases, a fencing generation on every lease, and advisory-lock schema creation that several hosts can run at once. Do not use this family when your application already owns a `DbContext` and EF migrations for the same tables; use [Entity Framework Core Storage](ef-core.md) and let one `SaveChanges` commit business rows and LiteBus rows together. Do not use it for projections either: no direct PostgreSQL projections package ships, so use Marten on PostgreSQL or EF Core for that axis.

## Packages

Reference one package per axis you use. Every package resolves Npgsql through the shared `LiteBus.Storage.PostgreSql` package, which holds the schema helpers, advisory locks, work signals, holds, and drift validation the axis packages build on.

| Package | Axis | Registration entry point |
| --- | --- | --- |
| `LiteBus.Inbox.Storage.PostgreSql` | Inbox | `inbox.UsePostgreSqlStorage(...)` |
| `LiteBus.Outbox.Storage.PostgreSql` | Outbox | `outbox.UsePostgreSqlStorage(...)` |
| `LiteBus.Saga.Storage.PostgreSql` | Saga | `saga.UsePostgreSqlStorage(...)` |
| `LiteBus.Commands.Storage.PostgreSql` | Command Idempotency | `commands.UsePostgreSqlIdempotencyStore(...)` |
| `LiteBus.Commands.Recurring.Storage.PostgreSql` | Recurring Lease | `commands.UsePostgreSqlRecurringLease(...)` |
| `LiteBus.Auditing.Storage.PostgreSql` | Auditing | `auditing.UsePostgreSqlStore(...)` |

## Shared Data Source

Ownership follows the overload you call, on every store builder in this family.

| Call | Who owns the data source | Disposal |
| --- | --- | --- |
| `UseDataSource(dataSource)` | Your application | You dispose the data source where you created it |
| `UseConnectionString(connectionString)` | The LiteBus module | The container disposes it at shutdown |

Build one `NpgsqlDataSource` and pass it to every store on the same database. Calling `UseConnectionString` on the inbox and again on the outbox creates two pools against one server and two sets of connection limits to tune. Use `UseConnectionString` for samples, tests, and small services where the module should create and register the data source.

```csharp
var dataSource = NpgsqlDataSource.Create(configuration.GetConnectionString("OrdersDb")!);

builder.AddInbox(inbox =>
{
    inbox.Contracts.Register<PlaceOrder>("orders.place", 1);
    inbox.UsePostgreSqlStorage(postgres => postgres.UseDataSource(dataSource));
    inbox.UseInProcessDispatch();
    inbox.EnableInboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
});

builder.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
    outbox.UsePostgreSqlStorage(postgres => postgres.UseDataSource(dataSource));
    outbox.UseInProcessDispatch();
    outbox.EnableOutboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
});
```

Register storage and a dispatcher before you enable a processor. Module build fails when a processor is enabled without a dispatcher, and each schema initializer runs as a startup task before processor loops start.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `UseDataSource` or `UseConnectionString` | Required | Module build fails with no data source |
| `UseOptions(...)` | Optional | Defaults apply: schema `public`, default table names |
| One dispatcher per axis | Required with a processor | Module build fails |
| `EnableInboxProcessor` / `EnableOutboxProcessor` | Required for background work | Rows wait until a caller drives the store directly |

## Inbox and Outbox Rows

Processors lease rows with `status`, `visible_after`, `lease_expires_at`, and `lease_generation`; the generation fences every lease so a slow host cannot complete work that a survivor already took over. Acceptance and enqueue deduplicate on a unique index over `(tenant_id, idempotency_key)`. Operators read the forensic columns on the same rows: `last_error`, `error_type`, `last_lease_owner`, and the `completed_at` or `published_at`, `last_attempted_at`, `first_failed_at`, and `dead_lettered_at` timestamps. The outbox table adds the routing columns `topic` and `handler` (the single addressed handler for per-handler delivery, or null for broadcast).

Transactional writers join your transaction when you register an `IPostgreSqlTransactionProvider` in the mediation scope and enable the ambient provider on the store builder with `EnableAmbientTransactionProvider()`. The inbox row or outbox row then commits or rolls back with the payment change in the same PostgreSQL transaction. See [Transactional Writes](../../durable-messaging/transactional-writes.md) for the full pattern.

## Saga

Register saga state and select PostgreSQL storage on the saga builder. Scale-out hosts share saga rows through the same leases as inbox and outbox rows, and the schema version 2 shape stores lifecycle status in `status` and `status_reason`.

```csharp
saga.DefineState<OrderSagaState>("order-saga");
saga.UsePostgreSqlStorage(postgres => postgres.UseDataSource(dataSource));
```

## Command Idempotency

`PostgreSqlIdempotencyStore` remembers claimed keys in `litebus_idempotency_keys` (schema version 1) so a repeat payment command is answered on any host without running the handler again. The claim inserts the key with its fingerprint and lets the primary key refuse the duplicate: a landed insert is granted with a fenced claim token, a refused insert against an applied row reports the stored payload, a fingerprint mismatch is reported when both fingerprints are set and differ, and a refused insert against a row still settling reports in-flight. The pipeline denies that delivery with `idempotency.in-flight`, so the caller retries after the first delivery settles. Completion and release land only while the row still carries the granted token; a settle after a takeover is a no-op.

```csharp
builder.AddCommands(commands =>
{
    commands.RegisterFromAssembly(typeof(ApplyPaymentCommand).Assembly);
    commands.EnableIdempotency();
    commands.UsePostgreSqlIdempotencyStore(postgres =>
    {
        postgres.UseDataSource(dataSource);
        postgres.UseOptions(new PostgreSqlIdempotencyStoreOptions
        {
            SchemaName = "public",
            TableName = "litebus_idempotency_keys",
            ClaimTimeout = TimeSpan.FromMinutes(10)
        });
    });
});
```

`ClaimTimeout` defaults to five minutes and must be positive; zero or negative fails composition, because every unsettled claim would be takeover-eligible at once. Keep the timeout comfortably longer than the slowest claiming mediation. Nothing expires an applied key: purge rows by `completed_at` when repeats are no longer expected. Each store call runs on its own connection, so claim the key through the same unit of work as the handler change when a crash between claim and change must not leave a key claimed for work that never happened. Declare keys and settlement on [Command Idempotency](../../policies/idempotency.md).

## Recurring Lease

`UsePostgreSqlRecurringLease` registers the renewable lease row in `litebus_recurring_leases` and the occurrence store in `litebus_recurring_occurrences`, so one host runs each due pass when several hosts poll the same schedule. A holder renews its row in the background (every third of `LeaseDuration` by default, 30 seconds); a holder that dies stops renewing, and the row becomes takeable when `expires_at` passes on the database clock. Each statement opens its own pooled connection and holds no connection between statements, so the lease works behind PgBouncer in transaction pooling mode. A loop opts in per registration:

```csharp
commands.UsePostgreSqlRecurringLease(postgres =>
{
    postgres.UseDataSource(dataSource);
    postgres.UseOptions(new PostgreSqlRecurringLeaseOptions
    {
        LeaseDuration = TimeSpan.FromSeconds(30)
    });
});

commands.AddRecurring(
    () => new SendDueRemindersCommand { BatchSize = 50 },
    host => host.RequireLease = true);
```

## Auditing

`LiteBus.Auditing.Storage.PostgreSql` stores audit records as rows in three tables in one schema: `litebus_audit_records` (staged and linked documents), `litebus_audit_heads` (one row per chain segment), and `litebus_audit_checkpoints` (stored checkpoints with publish state), at schema version 1. A record for a successful mediation stages through the ambient `IPostgreSqlTransactionProvider` transaction when one is active, so the record commits or rolls back with the handler change and the chain linker positions it after commit, in commit order. Records for denials, failures, cancellations, and invalid messages cannot ride that transaction, because the unit of work rolls it back on those paths; those records commit on their own connection at once, so a refusal is still recorded when the change it describes never commits. Register one audit store per composition: a second store call throws `LiteBusConfigurationException`.

```csharp
builder.AddAuditing(auditing => auditing
    .Capture(AuditCapture.WithChange())
    .UsePostgreSqlStore(postgres => postgres.UseDataSource(dataSource))
    .UseHashChain(chain => chain
        .CheckpointWhen(CheckpointPolicies.EveryRecords(100))));
```

With no chain configuration beyond `UseHashChain`, the store keeps `PostgreSqlAuditRecord` documents, hashes them with the `sha256-v2` scheme, and cuts a checkpoint every 100 records. The default segmenter, `PostgreSqlAuditRecordSegmenter`, assigns a record with a tenant to `{category}/{year}/{tenant}` and a record without a tenant to `{category}/{year}`, with `uncategorized` when no category is present, so one tenant never shares a segment with another. Segments open without a genesis document, and the segment metadata carries the tenant plus the `category` and `year` attributes, so listing, expiry, and erasure select segments without parsing keys. See [Auditing](../../policies/auditing.md) and [Audit Checkpoints and Anchors](audit-anchors.md).

## Advisory-Lock Holds

Register the PostgreSQL hold provider at the root composition boundary when holds must serialize payments for one order across hosts:

```csharp
services.AddLiteBus(liteBus =>
{
    liteBus.UsePostgreSqlHolds();
});
```

`PostgreSqlHoldProvider` runs each hold key as a transaction-scoped advisory lock (`pg_advisory_xact_lock` for exclusive keys, `pg_advisory_xact_lock_shared` for shared keys) on the connection and transaction exposed by `IPostgreSqlTransactionProvider` in the mediation scope. Keys acquire in sorted ordinal order with exclusive keys first, so concurrent mediations cannot deadlock on opposite orders. PostgreSQL releases the locks atomically on commit or rollback, and no unlock call exists. Acquire fails with `HoldConflictException` when the patience window passes, and the provider throws `InvalidOperationException` when no PostgreSQL transaction is active, because a hold outside the unit of work would protect nothing. Declare holds on [Concurrency Holds](../../policies/holds.md).

## LISTEN and NOTIFY Work Signals

By default the inbox and outbox processors poll on `PollInterval`. Set `UseListenNotify` to `true` in the store options to wake the processor on insert instead: an `AFTER INSERT` trigger notifies the store channel, the wait returns at once, and polling remains as the fallback when the poll interval elapses. There is no builder method for this setting; enable it through `UseOptions`, on the same options instance that carries any custom schema or table names:

```csharp
inbox.UsePostgreSqlStorage(postgres =>
{
    postgres.UseDataSource(dataSource);
    postgres.UseOptions(new PostgreSqlInboxStoreOptions
    {
        SchemaName = "public",
        TableName = "litebus_inbox_messages",
        UseListenNotify = true
    });
});
```

The canonical create scripts install the notify trigger unconditionally, so enabling the listener later needs no schema change. The listener holds one dedicated connection per store outside the pool. A pooler in transaction pooling mode reassigns that connection between statements and breaks the subscription; use session pooling, or leave `UseListenNotify` off behind such a pooler. When the listener connection breaks, the loop reconnects after one second and keeps polling meanwhile.

## Constraint Refusal Classifier

A unique or exclusion violation raised by a unit-of-work commit is a denial, not a fault in your handler: the message was well-formed, and committed state conflicts with the change it asked for. Register `PostgreSqlConstraintRefusalClassifier` through `UseFaultRefusalClassifierInstance` on the messaging builder to map named constraints to refusal codes, so a duplicate payment reference ends mediation as a denial value instead of a `PostgresException` at your boundary:

```csharp
builder.AddMessaging(messaging => messaging.UseFaultRefusalClassifierInstance(
    new PostgreSqlConstraintRefusalClassifier.Options(
        new Dictionary<string, string>
        {
            ["payments_reference_key"] = "payment.duplicate-reference"
        })));
```

The classifier recognizes only SQLSTATE `23505` (unique violation) and `23P01` (exclusion violation) whose constraint name appears in your map, compared ordinally because PostgreSQL constraint names are case sensitive. It walks the inner-exception chain and every exception in an `AggregateException`, because a batched commit wraps or aggregates the `PostgresException`. Unmapped violations and every other fault pass through untouched.

## Schema Management

LiteBus versions two different things. The contract version lives on each row (`contract_version`) and versions the JSON payload shape of one message type; you change it when you register a new message version. The table schema version lives in the `litebus_schema_versions` metadata table and versions the physical columns and indexes of one store table; LiteBus changes it when the shipped shape changes. One metadata table serves every store table in the database, with a primary key over `(component, schema_name, table_name)`.

| Component | Current version | Version constant |
| --- | --- | --- |
| Inbox | 1 | `PostgreSqlInboxSchema.CurrentSchemaVersion` |
| Outbox | 2 | `PostgreSqlOutboxSchema.CurrentSchemaVersion` |
| Saga | 2 | `PostgreSqlSagaSchema.CurrentSchemaVersion` |
| Auditing | 1 | `PostgreSqlAuditSchema.CurrentSchemaVersion` |
| Command Idempotency | 1 | `PostgreSqlIdempotencySchema.CurrentSchemaVersion` |
| Recurring Leases | 1 | `PostgreSqlRecurringLeaseSchema.CurrentSchemaVersion` |
| Recurring Occurrences | 2 | `PostgreSqlRecurringOccurrenceSchema.CurrentSchemaVersion` |

Pick one ownership model per environment. You can run migration-owned schema in production and host-created schema in development.

| Model | Your action | Startup behavior |
| --- | --- | --- |
| Migration-owned | Copy the shipped SQL or render `GetCreateScript(options)` into your migration pipeline | `EnsureSchemaCreationOnStartup = false`; validation still runs |
| Explicit bootstrap | Call `EnsureAsync(dataSource, options, cancellationToken)` from a deploy job | Idempotent; safe to run before hosts start |
| Host creation (default) | Register the store and change nothing | Initializer creates or upgrades, then validation runs |

Migration-owned deployments set `EnsureSchemaCreationOnStartup` to `false` in the store options and keep `ValidateSchemaCreationOnStartup` at `true` (set it explicitly on the saga, idempotency, and recurring options, which default it to `false`), so startup validates instead of creating. Call `DisableSchemaInitialization()` when you want no initializer at all; the tables must still exist before the first write. When both creation and validation are on, ensure runs first and validation second.

LiteBus ships the DDL as plain `.sql` files, embedded in the assembly for `EnsureAsync` and `GetCreateScript`, and as loose files under `sql/` in the NuGet package (`sql/inbox/v1/create.sql`, `sql/outbox/v2/create.sql`, `sql/saga/v2/upgrade.sql`, and the shared `sql/metadata/create.sql`). Runtime code never reads the loose files. Each schema type exposes the catalog as `SqlFiles` and renders a create script for your object names:

```csharp
var options = new PostgreSqlInboxStoreOptions
{
    SchemaName = "app",
    TableName = "litebus_inbox_messages"
};

var ddl = PostgreSqlInboxSchema.GetCreateScript(options);
File.WriteAllText("V001__litebus_inbox.sql", ddl);

await PostgreSqlInboxSchema.ValidateAsync(dataSource, options, cancellationToken);
```

Pass the same options instance to the store registration and to the schema helpers, so the script, the store, and validation all target the same table.

| Option | Default | Purpose |
| --- | --- | --- |
| `SchemaName` | `public` | Schema of the store table |
| `TableName` | Per store (see defaults) | Store table name |
| `MetadataSchemaName` | `public` | Schema of `litebus_schema_versions` |
| `MetadataTableName` | `litebus_schema_versions` | Version metadata table |
| `EnsureSchemaCreationOnStartup` | `true` | Create or upgrade at host startup |
| `ValidateSchemaCreationOnStartup` | `true` on inbox, outbox, audit; `false` on saga, idempotency, recurring | Fail startup on drift |
| `ValidateIndexesOnStartup` | `true` | Validation also checks required indexes |

`EnsureAsync` creates a missing table, applies shipped upgrades in order under an advisory lock when the existing shape matches an older known version, records the version, and validates columns, types, and indexes. Outbox version 1 to 2 adds the nullable `handler` column. Saga version 1 to 2 adds `status` and `status_reason`, backfills `status` from `is_completed`, and then drops `is_completed`. A table that matches no known version is never mutated automatically; `ValidateAsync` reports it instead. Schema creation is safe from several hosts at once: create statements use `IF NOT EXISTS`, and an advisory lock keyed `litebus:{component}:{schema}:{table}` lets one host create while the others wait and poll the metadata table.

Validation failure throws `PostgreSqlSchemaDriftException` with `Component`, `SchemaName`, `TableName`, `ExpectedVersion`, `ActualVersion`, and `Details` naming the missing or mismatched columns, types, or indexes. Treat drift as a deployment blocker and fix the database; do not catch and continue at startup. Each store also registers a schema diagnostic probe, so health checks report drift before traffic arrives. Schema operations log through `IPostgreSqlSchemaLogger` when you assign one to the options `Logger`, with no logging package dependency in `LiteBus.Storage.PostgreSql`.

## Next

- [Entity Framework Core Storage](ef-core.md) -- the same axes on a `DbContext` your migrations own.
- [SQLite Storage](sqlite.md) -- the same store contracts on a single-host file.
- [Storage Adapters](README.md) -- the full axis-by-store matrix.
