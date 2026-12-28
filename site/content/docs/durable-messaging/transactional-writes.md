# Transactional Writes

Transactional writes commit a domain change and its durable message row in one database transaction. This page shows which writer to inject for EF Core, PostgreSQL, SQLite, and Marten, and which registration each path needs.

Prerequisites: [Transactional Outbox](outbox.md), [Durable Inbox](inbox.md), and [ASP.NET Core, EF Core, and Transactional Outbox](../getting-started/aspnetcore-efcore-outbox.md).

## Why and When to Use

A command handler saves an order and raises an integration event. With separate transactions, two outcomes can survive a failure after the first commit: the outbox row commits and the order change rolls back, so you publish an event for state that never existed, or the order commits and the outbox row is missing, so the state change has no notification. A transactional writer removes both outcomes because the domain write and the message row commit or roll back together.

Use a transactional writer inside a handler or unit of work that already owns domain persistence. Do not use one at broker ingress, in background processors, or in tests without a shared domain write. Ingress accepts through `IInbox`, processors lease and dispatch through `IInbox` and `IOutbox` against the singleton store on pooled connections of their own, and in-memory tests commit each write at once because no database transaction exists.

## Choose a Writer

| Your stack | Inject | Commit point |
| --- | --- | --- |
| EF Core shared `DbContext` | `ITransactionalOutbox<TContext>` | `SaveChangesAsync` on that context |
| PostgreSQL with Marten, Dapper, or raw SQL | `ITransactionalOutbox` | Commit on `IPostgreSqlTransactionProvider` |
| SQLite with raw SQL or ADO.NET | `ITransactionalOutbox` | Commit on `ISqliteTransactionProvider` |
| Marten session for reads and writes | `ITransactionalOutbox` | `SaveChangesAsync` on the session |
| No shared transaction | `IOutbox` or `IInbox` | Each call commits at once |

The inbox names mirror the outbox names: `ITransactionalInbox<TContext>` for EF Core and `ITransactionalInbox` for the ambient and Marten paths. Batch writers exist on every API. A batch on an immediate writer commits in one store round trip, and a batch on a transactional writer stages inside the caller transaction and returns receipts in input order.

Participation follows four steps on every path: you open the transaction or own the context, you bind LiteBus to that boundary, the handler enqueues or accepts through the transactional writer, and you commit once. LiteBus never opens or commits your domain transaction.

## EF Core with a Shared DbContext

Install `LiteBus.Outbox.Storage.EntityFrameworkCore` and, for the inbox axis, `LiteBus.Inbox.Storage.EntityFrameworkCore`. Your context implements `IOutboxDbContext` and exposes the outbox set, as the sample context shows:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Orders/OrdersDbContext.cs#efcore-outbox-db-context -->
```csharp
namespace LiteBus.Samples.Documentation.Orders;

/// <summary>
///     Stores order state with the outbox rows committed in the same transaction.
/// </summary>
public sealed class OrdersDbContext : DbContext, IOutboxDbContext
{
    public OrdersDbContext(DbContextOptions<OrdersDbContext> options)
        : base(options)
    {
    }

    public DbSet<OutboxMessageEntity> OutboxMessages => Set<OutboxMessageEntity>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.GetModelBuilderConfiguration(
            new EntityFrameworkCoreOutboxStoreOptions(),
            EfCoreStorageProvider.PostgreSql);
    }
}
```

Register the factory, the interceptor, and the storage module together:

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `AddDbContextFactory<OrdersDbContext>` with the provider in its options | Required | The singleton store has no context factory |
| `options.AddLiteBusOutboxInterceptor(...)` in that options action | Required | Envelopes never stage on the context |
| `UseDbContext<OrdersDbContext>()` on the storage builder | Required | No `ITransactionalOutbox<OrdersDbContext>` resolves |
| `EnableSaveChangesInterceptor()` on the storage builder | Required | The interceptor type is absent from DI |
| `EnforceTransactionalSetup()` on the storage builder | Optional | A missing interceptor fails at first save, not at startup |

```csharp
builder.Services.AddDbContextFactory<OrdersDbContext>((serviceProvider, options) =>
    options.AddLiteBusOutboxInterceptor(
        serviceProvider.GetRequiredService<LiteBusOutboxSaveChangesInterceptor>()));

liteBus.AddOutbox(outbox =>
{
    outbox.UseEntityFrameworkCoreStorage(ef =>
    {
        ef.UseDbContext<OrdersDbContext>();
        ef.EnableSaveChangesInterceptor();
        ef.EnforceTransactionalSetup();
    });
    outbox.UseInProcessDispatch();
    outbox.EnableOutboxProcessor();
});
```

The factory supplies operation contexts to the singleton store and registers `OrdersDbContext` as a scoped service, which is the instance `ITransactionalOutbox<OrdersDbContext>` resolves. If the application also calls `AddDbContext<OrdersDbContext>`, pass `optionsLifetime: ServiceLifetime.Singleton`, because the singleton factory must not read scoped option configuration and scope validation rejects that combination in Development. LiteBus creates no service scope inside the EF Core store.

`EnforceTransactionalSetup()` fails module build when `EnableSaveChangesInterceptor()` was not called, so a missing interceptor fails at startup. The inbox builder carries the same three calls: `UseDbContext<TContext>()`, `EnableSaveChangesInterceptor()`, and `EnforceTransactionalSetup()`.

In the handler you stage the envelope, change domain state on the same context, and save once:

```csharp
await transactionalOutbox.EnqueueAsync(
    OutboxEnqueueItem<OrderSubmitted>.From(new OrderSubmitted(order.Id)),
    cancellationToken).ConfigureAwait(false);
order.MarkSubmitted();
await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
```

A duplicate `message_id` or idempotency key fails `SaveChangesAsync` and rolls back the whole unit of work. Pair the handler with a unit of work that commits the scoped context after a successful mediation:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Orders/OrderUnitOfWork.cs#efcore-outbox-unit-of-work -->
```csharp
namespace LiteBus.Samples.Documentation.Orders;

/// <summary>
///     Commits the scoped order context after a successful mediation.
/// </summary>
public sealed class OrderUnitOfWork : IUnitOfWork
{
    private readonly OrdersDbContext _dbContext;

    public OrderUnitOfWork(OrdersDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public Task CommitAsync(CancellationToken cancellationToken)
    {
        return _dbContext.SaveChangesAsync(cancellationToken);
    }
}
```

## PostgreSQL with an Ambient Transaction

Install `LiteBus.Outbox.Storage.PostgreSql`, `LiteBus.Inbox.Storage.PostgreSql` for the inbox axis, and `LiteBus.Storage.PostgreSql` for `IPostgreSqlTransactionProvider`. Create one `NpgsqlDataSource` per database and pass that same instance to inbox, outbox, and application libraries with `UseDataSource(dataSource)`. Separate `UseConnectionString` calls on inbox and outbox create two data sources against one database.

```csharp
var dataSource = NpgsqlDataSource.Create(configuration.GetConnectionString("Orders")!);
services.AddSingleton(dataSource);

liteBus.AddOutbox(outbox =>
{
    outbox.UsePostgreSqlStorage(postgres =>
    {
        postgres.UseDataSource(dataSource);
        postgres.EnableAmbientTransactionProvider();
    });
    outbox.UseInProcessDispatch();
    outbox.EnableOutboxProcessor();
});
```

Implement a scoped `IPostgreSqlTransactionProvider` that opens one connection and transaction for the unit of work:

```csharp
public sealed class PostgresOrderUnitOfWork : IPostgreSqlTransactionProvider, IAsyncDisposable
{
    private readonly NpgsqlDataSource _dataSource;
    private NpgsqlConnection? _connection;
    private NpgsqlTransaction? _transaction;

    public PostgresOrderUnitOfWork(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task BeginAsync(CancellationToken cancellationToken)
    {
        _connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        _transaction = await _connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
    }

    public bool TryGetCurrent(
        [NotNullWhen(true)] out NpgsqlConnection? connection,
        [NotNullWhen(true)] out NpgsqlTransaction? transaction)
    {
        connection = _connection;
        transaction = _transaction;
        return _connection is not null && _transaction is not null;
    }

    public async Task CommitAsync(CancellationToken cancellationToken)
    {
        if (_transaction is not null)
        {
            await _transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_transaction is not null)
        {
            await _transaction.DisposeAsync().ConfigureAwait(false);
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}
```

Register the unit of work and the provider alias, then activate the transaction before any handler resolves `ITransactionalOutbox`:

```csharp
services.AddScoped<PostgresOrderUnitOfWork>();
services.AddScoped<IPostgreSqlTransactionProvider>(sp => sp.GetRequiredService<PostgresOrderUnitOfWork>());
```

Enlist Marten on the same transaction when Marten owns the domain documents:

```csharp
await unitOfWork.BeginAsync(cancellationToken).ConfigureAwait(false);

if (!unitOfWork.TryGetCurrent(out _, out var transaction))
{
    throw new InvalidOperationException("Unit of work did not activate a transaction.");
}

await using var session = documentStore.LightweightSession(SessionOptions.ForTransaction(transaction));
session.Store(order);
await transactionalOutbox.EnqueueAsync(
    new OrderSubmitted(order.Id),
    cancellationToken).ConfigureAwait(false);
await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
await unitOfWork.CommitAsync(cancellationToken).ConfigureAwait(false);
```

Construct the session at the point of the write. Queries resolve a separate session and open no write transaction.

`ITransactionalOutbox` binds its store at resolution time, not at `EnqueueAsync` time. Under the default mode, a handler that injects it with no active unit of work fails at injection. The mode names that behavior:

| Mode | Behavior when no transaction is active |
| --- | --- |
| `RequireActiveTransaction` (default) | Resolution throws. Use in production handlers. |
| `AllowImmediateCommit` | Falls back to the singleton auto-commit store. Dev and tests. |

For explicit control without the ambient registration, bind a store to a connection and transaction you opened:

```csharp
var registration = serviceProvider.GetRequiredService<PostgreSqlOutboxStoreRegistration>();
await using var connection = await dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
await using var transaction = await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

var store = registration.CreateTransactionalStore(connection, transaction);
var writer = new StoreBoundTransactionalOutbox(
    store,
    serviceProvider.GetRequiredService<IOutboxEnvelopeFactory>());

await writer.EnqueueAsync(new OrderSubmitted(order.Id), cancellationToken).ConfigureAwait(false);
await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
```

The inbox manual bind follows the same pattern with `StoreBoundTransactionalInbox` and `PostgreSqlInboxStoreRegistration.CreateTransactionalStore`. Envelope factories resolve contracts and serialize payloads, so you never build envelopes by hand on either path.

## SQLite with an Ambient Transaction

Install `LiteBus.Inbox.Storage.Sqlite` and `LiteBus.Outbox.Storage.Sqlite`. Call `EnableAmbientTransactionProvider()` on the SQLite storage builder to register the scoped transactional writer, and supply an active `ISqliteTransactionProvider` in the current scope before the handler resolves it. Pass a `SqliteTransactionalWriteMode` to `EnableAmbientTransactionProvider(mode)` to replace the default `RequireActiveTransaction`.

Two shipped providers cover the common shapes. `SqliteUnitOfWork` in `LiteBus.Storage.Sqlite` opens a `BEGIN IMMEDIATE` transaction and serves as both the command unit of work and the `ISqliteTransactionProvider` for ADO.NET, Dapper, and EF Core on the same connection. `EfCoreSqliteUnitOfWork<TContext>` in `LiteBus.Storage.EntityFrameworkCore.Sqlite` goes one step further for an EF Core context: register it with `UseEfCoreSqliteUnitOfWork<TContext>()` on the command module builder, and `BeginAsync` enlists the context on the shared SQLite connection and transaction. Its `CommitAsync` calls `SaveChangesAsync` and then commits the shared transaction, so EF Core writes and ambient SQLite outbox, inbox, audit, and idempotency writes commit together.

```csharp
liteBus.AddCommands(commands =>
{
    commands.UseEfCoreSqliteUnitOfWork<OrdersDbContext>();
});

liteBus.AddOutbox(outbox =>
{
    outbox.UseSqliteStorage(sqlite =>
    {
        sqlite.UseConnectionString("Data Source=orders.db");
        sqlite.EnableAmbientTransactionProvider();
    });
});
```

When the composition reuses a caller-owned connection, the outbox builder names it `UseConnection(connection)` and the inbox builder names it `UseExistingConnection(connection)`. Both take an open `SqliteConnection` the caller owns.

## Marten with a Queued Session Writer

When one Marten `IDocumentSession` serves reads and writes and the application owns no transaction, use the queued writer instead of the ambient path. Call `UseMartenTransactionalOutbox()` on the PostgreSQL outbox storage builder. LiteBus does not register Marten. You register Marten with `AddMarten` against the same database, and the writer resolves the scoped `IDocumentSession` from the current scope:

```csharp
liteBus.AddOutbox(outbox =>
{
    outbox.UsePostgreSqlStorage(postgres =>
    {
        postgres.UseDataSource(dataSource);
        postgres.UseMartenTransactionalOutbox();
    });
});
```

`EnqueueAsync` queues the outbox insert on the session. The row writes only when the session saves, so documents and outbox rows commit together, and disposing the session without saving stores nothing:

```csharp
await using var session = documentStore.LightweightSession();
session.Store(order);
await transactionalOutbox.EnqueueAsync(
    new OrderSubmitted(order.Id),
    cancellationToken).ConfigureAwait(false);
await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
```

Do not combine `UseMartenTransactionalOutbox()` with `EnableAmbientTransactionProvider()`. Both register `ITransactionalOutbox`, so module build throws when both are configured. Pick the queued writer when the session is the transaction boundary, and pick the ambient provider when your own unit of work owns the transaction and Marten joins it.

## Analyzer Rules for Transactional Writes

| Rule | Reports | Fix |
| --- | --- | --- |
| LB1013 | `ITransactionalOutboxStore` injected without a `DbContext` | Inject `ITransactionalOutbox<TContext>` and the context |
| LB1015 | `EnforceTransactionalSetup()` without `EnableSaveChangesInterceptor()` | Add `EnableSaveChangesInterceptor()` in the same scope |
| LB1016 | `ITransactionalInboxStore` injected without a `DbContext` | Inject `ITransactionalInbox<TContext>` and the context |
| LB1025 | `IOutbox` injected in a command handler with transactional outbox configured | Inject `ITransactionalOutbox<TContext>` or `ITransactionalOutbox` |
| LB1026 | `ITransactionalOutbox<TContext>` for a context no `UseDbContext<TContext>()` configures | Configure that context on the storage builder |

See [Roslyn Analyzers](../reference/analyzers.md) for the full rule inventory.

## Common Failures

- The handler injects `IOutbox` while holding a domain transaction. The row commits at once on a separate connection, so a later rollback leaves a published event. Inject the transactional writer for the stack.
- The ambient provider is registered but never activated. `TryGetCurrent` returns false and resolution throws under `RequireActiveTransaction`. Activate the unit of work before the handler is resolved.
- A manual bind uses a different connection than the domain SQL. Both writes must name the same connection and transaction.
- Inbox and outbox each call `UseConnectionString` against one PostgreSQL database. Share one `NpgsqlDataSource` with `UseDataSource` on both builders.
- The processor is expected to reuse the request connection. Processors lease on pooled connections by design. The transactional boundary covers handler writes, not processor passes.

## Next

- [Transactional Outbox](outbox.md) for enqueue options, dispatch, and processor tuning.
- [Durable Inbox](inbox.md) for accept, lease, retry, and dead-letter behavior.
- [Unit of Work and Domain Events](../mediation/unit-of-work-and-domain-events.md) for staging domain events into the transactional writer.
