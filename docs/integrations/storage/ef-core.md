# Entity Framework Core Storage

Entity Framework Core storage stores LiteBus state in the DbContext your application already owns. Your EF migrations own every LiteBus table, and the store participates in your SaveChanges transaction when you attach the interceptor. This page covers all EF Core packages, model configuration, and provider limits.

Prerequisites: [Storage Adapters](README.md) and [ASP.NET Core, EF Core, and Transactional Outbox](../../getting-started/aspnetcore-efcore-outbox.md).

## Why and When to Use

Use EF Core storage when your application already owns a `DbContext` and EF migrations, and an order row plus its outbox row must commit together or not at all. The alternative is two transactions on two connections, where a crash between them leaves a committed order with no event or an event for an order that never committed. EF Core storage removes that gap: transactional writers stage rows on your scoped context, and the save-changes interceptor flushes them in the same `SaveChanges` call as the business change. Do not use this family when no `DbContext` owns the database; use the direct [PostgreSQL Storage](postgresql.md) stores and let LiteBus own the tables, or [SQLite Storage](sqlite.md) for a single-host file.

## Packages

Reference one package per axis you use. `LiteBus.Storage.EntityFrameworkCore` carries the shared provider types, lease execution, and column-type mapping the axis packages build on.

| Axis | Package | Registration entry point |
| --- | --- | --- |
| Inbox | `LiteBus.Inbox.Storage.EntityFrameworkCore` | `inbox.UseEntityFrameworkCoreStorage(...)` |
| Outbox | `LiteBus.Outbox.Storage.EntityFrameworkCore` | `outbox.UseEntityFrameworkCoreStorage(...)` |
| Saga | `LiteBus.Saga.Storage.EntityFrameworkCore` | `saga.UseEntityFrameworkCoreStorage<TContext>(...)` |
| Command Unit of Work and Idempotency | `LiteBus.Commands.Storage.EntityFrameworkCore` | `commands.UseEntityFrameworkCoreUnitOfWork<TContext>()` |
| Recurring Lease | `LiteBus.Commands.Recurring.Storage.EntityFrameworkCore` | `commands.UseEntityFrameworkCoreRecurringLease<TContext>(...)` |
| Auditing | `LiteBus.Auditing.Storage.EntityFrameworkCore` | `auditing.UseEntityFrameworkCoreStore<TContext>()` |
| Projections | `LiteBus.Projections.Storage.EntityFrameworkCore` | `projections.UseEntityFrameworkCoreStorage<TContext>(...)` |

## One DbContextFactory Registration

Register each context type once with `AddDbContextFactory<TContext>()`. That single call serves both registration shapes: the stores create and dispose one context per operation through `IDbContextFactory<TContext>`, and the same call registers `TContext` as a scoped service, which `ITransactionalOutbox<TContext>` and `ITransactionalInbox<TContext>` resolve inside the current scope. Configure the database provider in the same options action, alongside the interceptor attachment described below. If your application also calls `AddDbContext<TContext>()`, pass `optionsLifetime: ServiceLifetime.Singleton` so both registrations share one options configuration instead of building two different contexts.

Each context type implements the interface for every axis it carries, and exposes the matching `DbSet` properties. The context below carries both durable messaging axes:

```csharp
using LiteBus.Inbox.Storage.EntityFrameworkCore;
using LiteBus.Outbox.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

public sealed class OrdersDbContext : DbContext, IInboxDbContext, IOutboxDbContext
{
    public OrdersDbContext(DbContextOptions<OrdersDbContext> options)
        : base(options)
    {
    }

    public DbSet<InboxMessageEntity> InboxMessages => Set<InboxMessageEntity>();

    public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.GetModelBuilderConfiguration(
            new EntityFrameworkCoreInboxStoreOptions(),
            EfCoreStorageProvider.PostgreSql);
        modelBuilder.GetModelBuilderConfiguration(
            new EntityFrameworkCoreOutboxStoreOptions(),
            EfCoreStorageProvider.PostgreSql);
    }
}
```

Pass the same `SchemaName` and `TableName` values to the store options at registration and to `GetModelBuilderConfiguration` in `OnModelCreating`. The stores run raw lease SQL against the configured schema and table, while your migrations create the table the model describes; when the two diverge, inserts can land in one table while leasing queries another.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `AddDbContextFactory<TContext>(...)` once per context | Required | Stores cannot open contexts; scoped transactional writers have no context |
| Provider in the factory options (`UseNpgsql`, `UseSqlServer`, ...) | Required | Contexts open with no database provider configured |
| `ef.UseDbContext<TContext>()` on the axis builder | Required | The axis has no context binding at build |
| Interceptor on context options | Required for transactional outbox | Outbox rows commit apart from the business change |
| Dispatcher per axis, before the processor | Required with a processor | Module build fails with no dispatcher |

## Transactional Outbox with the SaveChanges Interceptor

The default store registration commits outbox rows through a factory context in its own unit of work. Attach the interceptor to make the outbox row part of your transaction: call `EnableSaveChangesInterceptor()` on the storage builder to register `LiteBusOutboxSaveChangesInterceptor` in DI, and attach that interceptor to your context options with `AddLiteBusOutboxInterceptor(...)` in the single `AddDbContextFactory` call. `EnforceTransactionalSetup()` fails module build when the interceptor was not enabled, instead of failing at the first `SaveChanges`.

```csharp
builder.Services.AddDbContextFactory<OrdersDbContext>((serviceProvider, options) =>
{
    options.UseNpgsql(builder.Configuration.GetConnectionString("OrdersDb")!);
    options.AddLiteBusOutboxInterceptor(
        serviceProvider.GetRequiredService<LiteBusOutboxSaveChangesInterceptor>());
});

builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(_ => { });

    liteBus.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);
        commands.UseUnitOfWork<OrderUnitOfWork>();
    });

    liteBus.AddEvents(events =>
    {
        events.RegisterFromAssembly(typeof(OrderSubmitted).Assembly);
    });

    liteBus.AddOutbox(outbox =>
    {
        outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
        outbox.UseEntityFrameworkCoreStorage(ef =>
        {
            ef.UseDbContext<OrdersDbContext>();
            ef.EnableSaveChangesInterceptor();
            ef.EnforceTransactionalSetup();
        });
        outbox.UseInProcessDispatch();
        outbox.EnableOutboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
    });
});
```

During `SavingChanges`, the interceptor copies queued envelopes into `IOutboxDbContext.OutboxMessages`, so domain entities and outbox rows share one EF transaction and commit or roll back together. Flushed rows carry the full staged envelope, including the per-handler delivery target. When the interceptor is enabled, the module also registers the non-generic `ITransactionalOutbox` over `ITransactionalOutbox<TContext>`, so `StageCollectedEvents()` drains collected domain events into the ambient EF transaction. To stage on an existing context without the interceptor, call `EfCoreOutboxStore.UseExistingDbContext(appDbContext)`, stage with `AddAsync`, and let your code own `SaveChanges`. The complete web-host wiring, including health checks, is in [ASP.NET Core, EF Core, and Transactional Outbox](../../getting-started/aspnetcore-efcore-outbox.md).

Harvest tracked domain events in the same `SaveChanges` call with `HarvestDomainEvents()` on the storage builder, or with the one-call form that registers storage, the interceptor, and the harvester together:

```csharp
builder.AddOutbox(outbox => outbox
    .StageCollectedEvents()
    .HarvestEfCoreDomainEvents<OrdersDbContext>());
```

The harvester reads every change-tracker entry of the scoped context, including aggregates that raised an event without a mapped property change, clears the events it moved so each stages once, and runs only when mediation succeeded. See [Unit of Work and Domain Events](../../mediation/unit-of-work-and-domain-events.md).

## Model Configuration Per Axis

LiteBus creates and upgrades no EF tables. Apply the model call for each axis in `OnModelCreating` and generate the migration from the complete current model, matching the EF shape to the PostgreSQL scripts (`lease_generation` fencing column, opaque payload text, nullable `trace_context`). The inbox and outbox calls take the store options and an optional `EfCoreStorageProvider`; the other axes expose an `AddLiteBus*Model` call that takes their store options. Passing the same options instance to registration and to the model call keeps the migration and the store on one table.

| Axis | Model call in `OnModelCreating` | Context interface |
| --- | --- | --- |
| Inbox | `GetModelBuilderConfiguration(options, provider)` | `IInboxDbContext` |
| Outbox | `GetModelBuilderConfiguration(options, provider)` | `IOutboxDbContext` |
| Saga | `AddLiteBusSagaModel(...)` | `ISagaDbContext` |
| Command Idempotency | `AddLiteBusIdempotencyModel(...)` | `IIdempotencyDbContext` |
| Recurring Lease | `AddLiteBusRecurringModel(...)` | `IRecurringDbContext` |
| Auditing | `GetModelBuilderConfiguration(options, provider)` | `IAuditDbContext` |
| Projections | `AddLiteBusProjectionModel(...)` | `IProjectionDbContext` |

The inbox context exposes `DbSet<InboxMessageEntity> InboxMessages` and the outbox context exposes `DbSet<OutboxMessageEntity> OutboxMessages`. The audit context exposes the segment heads and checkpoints sets; stored audit documents need no `DbSet` property until you map a custom document type, in which case the document must not declare its own `StagedAt` property, because the store orders unlinked documents by a shadow property with that name and model building fails on the collision.

## Providers and Key Length Bounds

Pass `EfCoreStorageProvider` to the inbox, outbox, and audit model calls so payload, trace, and indexed columns use the store types each provider expects. When you omit the provider, LiteBus leaves payload, trace, and string lengths to your own fluent configuration.

| Provider | EF package you reference | Payload and trace types |
| --- | --- | --- |
| PostgreSQL | `Npgsql.EntityFrameworkCore.PostgreSQL` | `TEXT` payload; nullable `jsonb` trace |
| SQL Server | `Microsoft.EntityFrameworkCore.SqlServer` | `nvarchar(max)` for both |
| MySQL | `MySql.EntityFrameworkCore` (Oracle) | `longtext` payload; `json` trace |
| SQLite | `Microsoft.EntityFrameworkCore.Sqlite` | `TEXT` for both |
| InMemory | `Microsoft.EntityFrameworkCore.InMemory` | `TEXT` for both; tests only |

Payload stays unbounded Unicode text on every provider: SQL Server `text` is a deprecated non-Unicode type and MySQL `text` holds at most 64 KB, so neither is used for stored envelopes. For SQL Server, pass `EfCoreStorageProvider.SqlServer` and LiteBus bounds `TenantId` with `HasMaxLength(256)` and `IdempotencyKey` with `HasMaxLength(450)`, so the composite unique index over `(tenant_id, idempotency_key)` stays at 1,412 bytes within SQL Server's 1,700-byte nonclustered index key limit. SQL Server applications set `SchemaName = "dbo"` in the store options so lease SQL matches the migration schema. When inference from the active context is unreliable, set `LeaseProvider` on `EntityFrameworkCoreInboxStoreOptions` (and the outbox equivalent) to name the provider explicitly.

Leasing uses provider skip-locked SQL: `FOR UPDATE SKIP LOCKED` on PostgreSQL and MySQL, `UPDLOCK` with `READPAST` and `ROWLOCK` on SQL Server. MySQL runs the claim in a `READ COMMITTED` transaction and the migration must include the `IX_LiteBus_Inbox_CreatedAt` and `IX_LiteBus_Outbox_CreatedAt` indexes for ordered concurrent claims. SQLite stores durable `DateTimeOffset` values as UTC ticks in the model and serializes claim writers through a serializable transaction, because SQLite allows one writer at a time. The in-memory provider leases under a process lock for unit tests.

MySQL support targets Oracle's `MySql.EntityFrameworkCore` provider, reported as `EfCoreRelationalProviderNames.OracleMySql`. Pomelo's provider is recognized by name but untested, because it had no release for EF Core 10 or later at the time of writing.

## Idempotency on the Transactional Path

`EfCoreInboxStore`, `EfCoreOutboxStore`, and the transactional writers honor `Idempotency.Keyed` accept and enqueue metadata:

| Conflict mode | Behavior on a duplicate key in one transaction |
| --- | --- |
| `ReturnExisting` (default) | Returns the existing receipt without a second row |
| `Strict` | Throws `IdempotencyConflictException` before `SaveChanges` when the row differs |

`Strict` compares the full staged row (message id, contract name and version, payload, key, correlation, causation, and tenant, plus topic and handler on the outbox); a byte-identical replay returns the stored receipt. The save-changes interceptor path does not deduplicate at enqueue time: a duplicate `(tenant_id, idempotency_key)` pair in one `SaveChanges` batch surfaces as a `DbUpdateException` from the unique filtered index and aborts your transaction. Use `ReturnExisting` on the transactional writers when silent deduplication is the behavior you want, and reserve the interceptor for envelopes staged without keys or where a duplicate should fail the unit of work.

## Command Unit of Work and Idempotency Store

`UseEntityFrameworkCoreUnitOfWork<TContext>()` commits the scoped context when a command mediation succeeds and rolls back the opened transaction when it does not. `UseEntityFrameworkCoreIdempotencyStore<TContext>(...)` registers the EF Core idempotency store as a command child module; the context must implement `IIdempotencyDbContext`, and the application owns the table through `AddLiteBusIdempotencyModel` in `OnModelCreating`.

```csharp
builder.AddCommands(commands =>
{
    commands.RegisterFromAssembly(typeof(ApplyPaymentCommand).Assembly);
    commands.EnableIdempotency();
    commands.UseEntityFrameworkCoreUnitOfWork<OrdersDbContext>();
    commands.UseEntityFrameworkCoreIdempotencyStore<OrdersDbContext>(options =>
    {
        options.ClaimTimeout = TimeSpan.FromMinutes(10);
    });
});
```

`EntityFrameworkCoreIdempotencyStoreOptions` carries `SchemaName` (null by default), `TableName` (`litebus_idempotency_keys`), `ClaimTimeout` (five minutes by default, must be positive), and `Provider` (null by default, which selects the provider column types in the model). Pass the same options to the store registration and to `AddLiteBusIdempotencyModel`. Claim behavior matches the other durable stores: a landed insert is granted with a fenced token, an applied row reports its stored payload, a fingerprint mismatch is reported when both sides set one, and a row still settling reports in-flight for the caller to retry. For recurring commands, `UseEntityFrameworkCoreRecurringLease<TContext>(...)` registers the lease and occurrence stores on a context implementing `IRecurringDbContext`, with the table mapping from `AddLiteBusRecurringModel`. See [Command Idempotency](../../policies/idempotency.md) and [Recurring Commands](../../policies/recurring-commands.md).

## Saga

`UseEntityFrameworkCoreStorage<TContext>(...)` on the saga builder stores saga state as `SagaStateEntity` rows on a context implementing `ISagaDbContext`, which exposes `DbSet<SagaStateEntity> SagaStates`. You define an order saga once with `DefineState<TState>(...)` and keep the same definition when you change stores; only the storage registration and the model call differ. `EntityFrameworkCoreSagaStoreOptions` carries `SchemaName` (null by default), `TableName` (`litebus_saga_states` by default), and `Provider` (null by default, resolved from the context). Pass the same options to `AddLiteBusSagaModel(...)` in `OnModelCreating`, with the provider when you need provider-specific payload column types. The model keys each row on `(CorrelationId, SagaType, TenantId)` and carries `OptimisticLockVersion` as a concurrency token, so a stale handler fails instead of overwriting newer saga state. See [Sagas](../../durable-messaging/sagas.md) for saga definitions and timeouts.

```csharp
saga.DefineState<OrderSagaState>("order-saga");
saga.UseEntityFrameworkCoreStorage<OrdersDbContext>(options =>
{
    options.Provider = EfCoreStorageProvider.PostgreSql;
});
```

## Auditing and Projections

`UseEntityFrameworkCoreStore<TContext>()` stores audit records as entities on a context implementing `IAuditDbContext`. A record for a successful mediation stages on the scoped context and commits with the same `SaveChanges` as the handler change; records for denials, failures, cancellations, and invalid messages stage on an isolated context from `IDbContextFactory<TContext>` and save at once, because the scoped unit of work rolls back on those paths. The store registers the scoped `IAuditDbContext` and an `IAuditDbContextFactory` over the factory as default ports, so the single `AddDbContextFactory` registration above is the only context registration the audit axis needs. Register one audit store per composition; a second throws `LiteBusConfigurationException`. With `UseHashChain`, the chain stores `EfCoreAuditRecord` documents segmented by `{category}/{year}/{tenant}` (or `{category}/{year}` without a tenant), hashed with `sha256-v2`, checkpointing every 100 records when you configure `CheckpointPolicies.EveryRecords(100)`. See [Auditing](../../policies/auditing.md).

Projections read and write through `UseEntityFrameworkCoreStorage<TContext>(...)` on the projection builder, with the table mapping from `AddLiteBusProjectionModel` on a context implementing `IProjectionDbContext`. See [Projections](../../policies/projections.md) for how projection handlers run in a unit of work.

## EF Core SQLite Unit of Work Bridge

`LiteBus.Storage.EntityFrameworkCore.Sqlite` bridges the EF Core unit of work to a shared SQLite transaction. `UseEfCoreSqliteUnitOfWork<TContext>()` registers `EfCoreSqliteUnitOfWork<TContext>` as the command unit of work and exposes `IUnitOfWork`, `IUnitOfWorkBoundary`, and `ISqliteTransactionProvider` in the mediation scope, so EF commands and raw SQLite work share one transaction on one connection.

```csharp
commands.UseEfCoreSqliteUnitOfWork<OrdersDbContext>(sqlite =>
    sqlite.UseConnectionString("Data Source=orders.db"));
```

Overloads accept no arguments (resolve a registered `SqliteConnectionFactory` from DI), a connection string with optional `SqlitePragmaOptions`, an existing `SqliteConnectionFactory`, or a configuration action over `EfCoreSqliteUnitOfWorkModuleBuilder` with `UseConnectionString`, `UseConnectionFactory`, `UseConnectionOptions`, and `UseExistingConnection`. Use the plain `UseEntityFrameworkCoreUnitOfWork<TContext>()` when EF Core alone owns the transaction, and use the direct stores on [SQLite Storage](sqlite.md) when no `DbContext` is involved. The SQLite writer limit still applies: one writer at a time, sized for single-host deployments.

## Next

- [PostgreSQL Storage](postgresql.md) -- the same axes when LiteBus owns the tables through Npgsql scripts.
- [SQLite Storage](sqlite.md) -- direct SQLite stores and the EF Core SQLite bridge in context.
- [Transactional Writes](../../durable-messaging/transactional-writes.md) -- staging inbox and outbox rows in your existing transaction.
