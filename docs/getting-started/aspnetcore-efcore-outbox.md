# ASP.NET Core, EF Core, and Transactional Outbox

You register an ASP.NET Core host with EF Core commands and a transactional outbox in one Program.cs pass. This page shows the complete registration and states what fails when you omit each line. Add the database provider call named after the snippet before you run the registration.

Prerequisites: [Getting Started](README.md) and [Transactional Outbox](../durable-messaging/outbox.md).

## Why and When to Use

You need this shape when a command handler changes EF Core state and must publish an event in the same commit, because publishing after `SaveChangesAsync` can lose the event when the process stops between the two calls. The outbox interceptor writes the envelope row inside the domain transaction, so the order row and the event row commit together or not at all.

Use this registration when EF Core owns your business writes and stored events must survive a restart. Do not use it for a read-only host, for a host with no EF Core context, or when an in-process publish with no delivery guarantee is acceptable; mediate directly instead and read [Commands](../mediation/commands.md).

## Packages to Install

```bash
dotnet add package LiteBus.Commands.Extensions.Microsoft.DependencyInjection
dotnet add package LiteBus.Events.Extensions.Microsoft.DependencyInjection
dotnet add package LiteBus.Outbox.Storage.EntityFrameworkCore
dotnet add package LiteBus.Outbox.Dispatch.InProcess
dotnet add package LiteBus.Extensions.Diagnostics.HealthChecks
dotnet add package LiteBus.Extensions.AspNetCore
```

The semantic `*.Extensions.Microsoft.DependencyInjection` packages pull in the messaging core and the `AddLiteBus` runtime adapter transitively. The outbox storage and dispatch packages pull in the `LiteBus.Outbox` core transitively. Install only the modules your host runs.

| Extension | NuGet package |
| --- | --- |
| `UseEntityFrameworkCoreStorage(...)` | `LiteBus.Outbox.Storage.EntityFrameworkCore` |
| `UseInProcessDispatch()` | `LiteBus.Outbox.Dispatch.InProcess` |
| `AddLiteBus(...)` on `IHealthChecksBuilder` | `LiteBus.Extensions.Diagnostics.HealthChecks` |
| `AddLiteBusManagement(...)`, `AddLiteBusManagementEndpoints()` | `LiteBus.Extensions.AspNetCore` |

## The Complete Registration

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Program.cs#efcore-outbox-program -->
```csharp
var builder = WebApplication.CreateBuilder(args);

// Required: one factory registration. EfCoreOutboxStore creates and disposes one context per
// operation through IDbContextFactory<OrdersDbContext>, and the same call registers
// OrdersDbContext as a scoped service, which ITransactionalOutbox<OrdersDbContext> resolves.
// Configure the database provider (such as options.UseNpgsql(connectionString)) in this
// lambda alongside the interceptor.
builder.Services.AddDbContextFactory<OrdersDbContext>((serviceProvider, options) =>
    options.AddLiteBusOutboxInterceptor(
        serviceProvider.GetRequiredService<LiteBusOutboxSaveChangesInterceptor>()));

// Required: messaging, commands with a unit of work, events, and the outbox.
builder.Services.AddLiteBus(liteBus =>
{
    // Required: message contracts, serialization, and the mediation core.
    // The outbox module declares a dependency on messaging and does not register it.
    liteBus.AddMessaging(_ =>
    {
    });

    liteBus.AddCommands(commands =>
    {
        // Required: discovers command handlers in the application assembly.
        commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);

        // Required: commits the staged unit of work after every successful mediation.
        // EnableImmediateDispatch fails composition without a registered IUnitOfWork.
        commands.UseUnitOfWork<OrderUnitOfWork>();
    });

    liteBus.AddEvents(events =>
    {
        // Required: discovers the event handlers in-process dispatch publishes to.
        events.RegisterFromAssembly(typeof(OrderSubmitted).Assembly);
    });

    liteBus.AddOutbox(outbox =>
    {
        // Required: one stable contract name and version per stored event type.
        outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);

        outbox.UseEntityFrameworkCoreStorage(ef =>
        {
            // Required: binds the store and ITransactionalOutbox<TContext> to OrdersDbContext.
            ef.UseDbContext<OrdersDbContext>();

            // Required: registers LiteBusOutboxSaveChangesInterceptor in DI so the
            // AddDbContextFactory call above can attach it.
            ef.EnableSaveChangesInterceptor();

            // Optional but recommended: fails module build when EnableSaveChangesInterceptor
            // was not called, instead of failing at the first SaveChanges.
            ef.EnforceTransactionalSetup();
        });

        // Required: exactly one dispatcher. The processor has nothing to dispatch through
        // without it, and module build fails when the processor is enabled without one.
        outbox.UseInProcessDispatch();

        // Optional: one envelope per subscribed handler, each with its own retry and replay.
        // Required when a handler class carries [DispatchImmediately]: without per-handler
        // delivery, only an event type carrying the attribute is immediate.
        outbox.EnablePerHandlerDelivery();

        // Optional: dispatches staged immediate envelopes right after the commit, with the
        // processor as the fallback. Requires the unit of work, the dispatcher, and a store
        // implementing IOutboxTargetedLeaseStore; FallbackDelay must exceed Timeout.
        outbox.EnableImmediateDispatch(dispatch =>
        {
            dispatch.Timeout = TimeSpan.FromSeconds(10);
            dispatch.FallbackDelay = TimeSpan.FromSeconds(30);
        });

        // Required for background publication: polls due envelopes and dispatches them.
        // Without it, only immediate dispatch (when enabled) publishes anything.
        outbox.EnableOutboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));

        // Optional: deletes published rows older than the retention period on a schedule.
        // Without Retention the cleanup service exits without deleting anything; with
        // Retention it deletes published rows older than that period on the interval below.
        outbox.EnableCleanup(cleanup =>
        {
            cleanup.Interval = TimeSpan.FromHours(1);
            cleanup.Retention = TimeSpan.FromDays(30);
        });
    });
});

// Optional: exposes manifest diagnostic probes as an ASP.NET Core health check.
// Without it, probes still run through GET /litebus/health when mapped below.
builder.Services.AddHealthChecks().AddLiteBus(options =>
{
    options.FailHealthWhenNoProbes = true;
    options.DiagnosticChecks = new DiagnosticCheckRunOptions
    {
        Timeout = TimeSpan.FromSeconds(3),
        MaxParallelism = 4,
        RunTimeout = TimeSpan.FromSeconds(10)
    };
});

// Optional: registers management endpoint options. Registration is optional and
// defaults apply when it is omitted: the routes below are still mapped, and with
// no policy set they require any authenticated caller. Register authentication
// and the LiteBusOperator authorization policy before mapping, or set
// AllowAnonymousManagement for local demos only. The diagnostic run options
// match the health check registration above so both health endpoints apply the
// same per-probe timeout and total budget.
builder.Services.AddLiteBusManagement(options =>
{
    options.AuthorizationPolicy = "LiteBusOperator";
    options.DiagnosticChecks = new DiagnosticCheckRunOptions
    {
        Timeout = TimeSpan.FromSeconds(3),
        MaxParallelism = 4,
        RunTimeout = TimeSpan.FromSeconds(10)
    };
});

var app = builder.Build();

// Optional host wiring: exposes the health check registered above.
app.MapHealthChecks("/health");

// Optional: maps the outbox operator routes plus GET /litebus/health. Requires
// authentication unless AllowAnonymousManagement is set for local demos. Inbox
// operator routes return 404 in this composition until an inbox module is added.
app.AddLiteBusManagementEndpoints();

app.Run();
```

The registration has a single context lambda: the one `AddDbContextFactory<OrdersDbContext>` call configures the context options for both the factory-created contexts the store uses and the scoped `OrdersDbContext` the same call registers. The compiled snippet shows the interceptor call only and configures no database provider. Add the provider call for the database in use (such as `options.UseNpgsql(connectionString)`) in that single lambda, alongside `AddLiteBusOutboxInterceptor`.

## Registration Line Reference

| Statement | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `AddDbContextFactory<OrdersDbContext>` with interceptor | Required | Store has no factory and handler context has no scoped context; startup check fails naming the missing registration |
| Provider call in the factory lambda (such as `UseNpgsql`) | Required | Context has no database to connect to; first use fails |
| `AddMessaging` | Required | Composition fails; the outbox module requires messaging and no semantic module registers it |
| `RegisterFromAssembly` on commands and events | Required | Commands have no handler; in-process dispatch finds no subscriber for stored events |
| `UseUnitOfWork<OrderUnitOfWork>` | Required | Nothing commits staged work after mediation; `EnableImmediateDispatch` fails composition |
| `Contracts.Register<OrderSubmitted>` | Required per stored type | Enqueue fails contract resolution for the unregistered event type |
| `UseDbContext<OrdersDbContext>` | Required | Module build throws `DurableStorageConfigurationException`; `ITransactionalOutbox<OrdersDbContext>` never registers |
| `EnableSaveChangesInterceptor` | Required | Interceptor absent from DI; the factory lambda throws when a context is first built |
| `EnforceTransactionalSetup` | Optional, recommended | Missing interceptor call surfaces at first `SaveChanges` instead of at module build |
| `UseInProcessDispatch` | Required, exactly one dispatcher | Module build fails with the processor enabled and no dispatcher; a second dispatcher throws |
| `EnablePerHandlerDelivery` | Optional; required for handler `[DispatchImmediately]` | One envelope per event; handler-level attribute has no immediate effect |
| `EnableImmediateDispatch` | Optional | Immediate handlers wait for the processor poll instead of running after the commit |
| `EnableOutboxProcessor` | Required for background publication | Stored envelopes never lease or dispatch, except through immediate dispatch when enabled |
| `EnableCleanup` with `Retention` | Optional | Terminal rows accumulate; cleanup without `Retention` deletes nothing |
| `AddHealthChecks().AddLiteBus(...)` | Optional | No ASP.NET Core readiness signal; probes still run through the management health route |
| `AddLiteBusManagement` and `AddLiteBusManagementEndpoints` | Optional | No operator routes for queries, processor control, retention, or diagnostics |

## Supporting Types

The registration references application types in the `Orders` namespace. The context implements `IOutboxDbContext` and maps the outbox table in `OnModelCreating`:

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

The unit of work commits the scoped context. EF Core needs no explicit begin, because `SaveChangesAsync` is the commit:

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

The command and the stored event are plain records. The command carries `ICommand`; the event needs no marker interface because the outbox contract registration names its stored shape:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Orders/PlaceOrderCommand.cs#efcore-outbox-command -->
```csharp
/// <summary>
///     Requests placement of a new order through the command mediator.
/// </summary>
/// <param name="OrderId">The caller-supplied order identifier.</param>
/// <param name="Amount">The order total.</param>
public sealed record PlaceOrderCommand(Guid OrderId, decimal Amount) : ICommand;
```

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Orders/OrderSubmitted.cs#efcore-outbox-event -->
```csharp
/// <summary>
///     Announces that an order was placed and stored in the outbox.
/// </summary>
public sealed record OrderSubmitted
{
    /// <summary>
    ///     Identifier of the order that was placed.
    /// </summary>
    public Guid OrderId { get; init; }
}
```

The command handler stages the event through `ITransactionalOutbox<OrdersDbContext>` before the commit, so the outbox row joins the domain transaction:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/OutboxEnqueueSnippet.cs#efcore-outbox-enqueue -->
```csharp
await transactionalOutbox.EnqueueAsync(
    new OrderSubmitted { OrderId = order.Id },
    cancellationToken).ConfigureAwait(false);
```

A handler whose effect must be visible before the caller continues carries `[DispatchImmediately]` and needs per-handler delivery plus `EnableImmediateDispatch` from the registration above:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Orders/OrderProjectionHandler.cs#efcore-outbox-immediate-handler -->
```csharp
namespace LiteBus.Samples.Documentation.Orders;

/// <summary>
///     Updates the order projection as soon as the order event is published.
/// </summary>
[DispatchImmediately]
public sealed class OrderProjectionHandler : IEventHandler<OrderSubmitted>
{
    private readonly IOrderProjectionStore _projectionStore;

    public OrderProjectionHandler(IOrderProjectionStore projectionStore)
    {
        _projectionStore = projectionStore;
    }

    public Task HandleAsync(OrderSubmitted message, CancellationToken cancellationToken = default)
    {
        return _projectionStore.UpsertAsync(message.OrderId, cancellationToken);
    }
}
```

## Namespaces

| Type | Namespace |
| --- | --- |
| `ICommandMediator`, `ICommandHandler<TCommand>` | `LiteBus.Commands.Abstractions` |
| `IEventHandler<TEvent>` | `LiteBus.Events.Abstractions` |
| `IUnitOfWork`, `DispatchImmediatelyAttribute` | `LiteBus.Messaging.Abstractions` |
| `IOutbox`, `ITransactionalOutbox<TContext>`, `OutboxEnqueueItem<TEvent>` | `LiteBus.Outbox.Abstractions` |
| `IOutboxDbContext`, `OutboxMessageEntity`, `LiteBusOutboxSaveChangesInterceptor` | `LiteBus.Outbox.Storage.EntityFrameworkCore` |
| `LiteBusHealthCheckOptions` and the `AddLiteBus` health extension | `LiteBus.Extensions.Diagnostics.HealthChecks` |
| `DiagnosticCheckRunOptions` | `LiteBus.Runtime.Abstractions.Diagnostics` |
| `AddLiteBusManagement`, `AddLiteBusManagementEndpoints` | `LiteBus.Extensions.AspNetCore` |

`LiteBusHealthCheckOptions.FailHealthWhenNoProbes` is read by `LiteBusHealthCheck` when the check runs, not by the `AddLiteBus` extension method, which validates `DiagnosticChecks`.

## Next

- [Transactional Writes](../durable-messaging/transactional-writes.md) for writer choice and interceptor behavior.
- [Entity Framework Core Storage](../integrations/storage/ef-core.md) for schema ownership, columns, and provider mapping.
- [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) for probes and metric export.
- [Management Endpoints and Message States](../operations/management-endpoints.md) for the route inventory and authorization.
