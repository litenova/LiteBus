# LiteBus

![LiteBus logo](https://raw.githubusercontent.com/litenova/LiteBus/main/assets/logo/png/icon-128.png)

[![CI status](https://github.com/litenova/LiteBus/actions/workflows/ci.yml/badge.svg)](https://github.com/litenova/LiteBus/actions/workflows/ci.yml)
[![NuGet version](https://img.shields.io/nuget/v/LiteBus.svg)](https://www.nuget.org/packages/LiteBus)
[![NuGet downloads](https://img.shields.io/nuget/dt/LiteBus.svg)](https://www.nuget.org/packages/LiteBus)
[![.NET 10 | 11](https://img.shields.io/badge/.NET-10.0%20%7C%2011.0-512BD4)](https://dotnet.microsoft.com/download/dotnet)
[![MIT license](https://img.shields.io/github/license/litenova/LiteBus)](https://github.com/litenova/LiteBus/blob/main/LICENSE)

LiteBus routes commands, queries, and events to handlers in .NET applications. You get one handler pipeline with guards, validators, and completion handlers, plus opt-in durable inbox, outbox, and saga modules. LiteBus targets .NET 10 and .NET 11 and ships under the MIT license, free for commercial use.

Full documentation: [litebus.io/docs](https://litebus.io/docs)

## Table of Contents

- [Features](#features)
- [Installation](#installation)
- [Usage](#usage)
- [Examples](#examples)
- [Packages](#packages)
- [Documentation](#documentation)
- [Contributing](#contributing)
- [Support](#support)
- [Security](#security)
- [License](#license)

## Features

| Area | What you get |
| --- | --- |
| Messages | Commands, queries, streaming queries (`IAsyncEnumerable`), and events, each with its own mediator |
| Pipeline | Guards, validators, shortcuts, pre-handlers, context loaders, the main handler, post-handlers, error handlers, and completion handlers, in that order |
| Decisions | Guards that deny, validators that reject, and shortcuts that answer before the handler runs |
| Handler selection | Priorities, tags, predicates, polymorphic dispatch, generic messages, and open generic handlers |
| Cross-cutting | Idempotency, auditing, authorization, tenancy, and holds declared per message |
| Context | Execution context with shared items, tags, execution identity, and per-mediation data |
| Durable messaging | Inbox, transactional outbox, sagas, projections, scheduling, retries, and dead-lettering |
| Storage | Five store families: PostgreSQL, SQLite, Entity Framework Core, Marten, and in-memory |
| Brokers | RabbitMQ, Kafka, AWS SQS, Azure Service Bus, and in-memory |
| Hosting | Microsoft DI or Autofac, Generic Host, health checks, management endpoints, and OpenTelemetry |
| Tooling | Roslyn analyzers `LB1001` through `LB1036` and test harnesses |

## Installation

LiteBus targets .NET 10 and .NET 11. For commands, queries, and events on Microsoft dependency injection, install one package:

```bash
dotnet add package LiteBus.Extensions.Microsoft.DependencyInjection
```

To install only the modules you use, or to use Autofac, reference the per-module packages instead:

```bash
dotnet add package LiteBus.Commands.Extensions.Microsoft.DependencyInjection
dotnet add package LiteBus.Queries.Extensions.Autofac
```

Durable messaging, storage, and broker support are separate packages. See [Packages](#packages).

## Usage

Register LiteBus and discover the handlers in your assembly:

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(_ => { });
    liteBus.AddCommands(c => c.RegisterFromAssembly(typeof(Program).Assembly));
    liteBus.AddQueries(q => q.RegisterFromAssembly(typeof(Program).Assembly));
    liteBus.AddEvents(e => e.RegisterFromAssembly(typeof(Program).Assembly));
});
```

Define a command and its handler. The handler receives its dependencies through the constructor:

```csharp
public sealed record PlaceOrder(Guid CustomerId, decimal TotalAmount) : ICommand<Guid>;

public interface IOrderStore
{
    Task SaveAsync(Guid orderId, Guid customerId, decimal totalAmount, CancellationToken cancellationToken);
}

public sealed class PlaceOrderHandler : ICommandHandler<PlaceOrder, Guid>
{
    private readonly IOrderStore _orders;

    public PlaceOrderHandler(IOrderStore orders) => _orders = orders;

    public async Task<Guid> HandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        var orderId = Guid.NewGuid();
        await _orders.SaveAsync(orderId, command.CustomerId, command.TotalAmount, cancellationToken);
        return orderId;
    }
}
```

Inject `ICommandMediator` and send the command:

```csharp
var orderId = await commandMediator.SendAsync(new PlaceOrder(customerId, 149.99m), cancellationToken);
```

[Getting Started](https://litebus.io/docs/getting-started) walks through queries, events, and handler discovery with a complete order application.

## Examples

### Queries and Streaming Queries

```csharp
public sealed record OrderSummary(Guid OrderId, decimal TotalAmount, string Status);

public sealed record GetOrderSummary(Guid OrderId) : IQuery<OrderSummary?>;
public sealed record StreamCustomerOrders(Guid CustomerId) : IStreamQuery<OrderSummary>;

public interface IOrderReadStore
{
    Task<OrderSummary?> FindAsync(Guid orderId, CancellationToken cancellationToken);
    IAsyncEnumerable<OrderSummary> StreamByCustomerAsync(Guid customerId, CancellationToken cancellationToken);
}

public sealed class GetOrderSummaryHandler : IQueryHandler<GetOrderSummary, OrderSummary?>
{
    private readonly IOrderReadStore _readStore;

    public GetOrderSummaryHandler(IOrderReadStore readStore) => _readStore = readStore;

    public Task<OrderSummary?> HandleAsync(GetOrderSummary query, CancellationToken cancellationToken = default)
        => _readStore.FindAsync(query.OrderId, cancellationToken);
}

public sealed class StreamCustomerOrdersHandler : IStreamQueryHandler<StreamCustomerOrders, OrderSummary>
{
    private readonly IOrderReadStore _readStore;

    public StreamCustomerOrdersHandler(IOrderReadStore readStore) => _readStore = readStore;

    public async IAsyncEnumerable<OrderSummary> StreamAsync(
        StreamCustomerOrders query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var order in _readStore.StreamByCustomerAsync(query.CustomerId, cancellationToken))
            yield return order;
    }
}

var summary = await queryMediator.QueryAsync(new GetOrderSummary(orderId), cancellationToken);

await foreach (var item in queryMediator.StreamAsync(new StreamCustomerOrders(customerId), cancellationToken))
    Console.WriteLine(item.Status);
```

See [Queries and Streaming](https://litebus.io/docs/mediation/queries).

### Events With Ordered Handlers

Events can be plain records with no LiteBus dependency. Every handler runs, and `HandlerPriority` sets the order:

```csharp
public sealed record OrderShipped(Guid OrderId, string TrackingNumber);

public interface IOrderProjectionStore
{
    Task RecordShipmentAsync(Guid orderId, string trackingNumber, CancellationToken cancellationToken);
}

public interface IShipmentNotifier
{
    Task SendTrackingEmailAsync(Guid orderId, string trackingNumber, CancellationToken cancellationToken);
}

[HandlerPriority(1)]
public sealed class RecordShipment : IEventHandler<OrderShipped>
{
    private readonly IOrderProjectionStore _projection;

    public RecordShipment(IOrderProjectionStore projection) => _projection = projection;

    public Task HandleAsync(OrderShipped message, CancellationToken cancellationToken = default)
        => _projection.RecordShipmentAsync(message.OrderId, message.TrackingNumber, cancellationToken);
}

[HandlerPriority(2)]
public sealed class SendShippingEmail : IEventHandler<OrderShipped>
{
    private readonly IShipmentNotifier _notifier;

    public SendShippingEmail(IShipmentNotifier notifier) => _notifier = notifier;

    public Task HandleAsync(OrderShipped message, CancellationToken cancellationToken = default)
        => _notifier.SendTrackingEmailAsync(message.OrderId, message.TrackingNumber, cancellationToken);
}

await eventMediator.PublishAsync(new OrderShipped(orderId, trackingNumber), cancellationToken: cancellationToken);
```

See [Events](https://litebus.io/docs/mediation/events) and [The Handler Pipeline](https://litebus.io/docs/mediation/pipeline).

### Validators, Pre-Handlers, and Post-Handlers

```csharp
public sealed class PlaceOrderValidator : ICommandValidator<PlaceOrder>
{
    public Task<Validity> ValidateAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        if (command.CustomerId == Guid.Empty)
            return Task.FromResult(Validity.Invalid("CustomerId is required.", nameof(command.CustomerId)));

        if (command.TotalAmount <= 0m)
            return Task.FromResult(Validity.Invalid("TotalAmount must be positive.", nameof(command.TotalAmount)));

        return Task.FromResult(Validity.Valid);
    }
}

public interface IOrderRequestLog
{
    Task RecordPlacementAsync(Guid customerId, decimal totalAmount, CancellationToken cancellationToken);
}

public sealed class RecordOrderRequest : ICommandPreHandler<PlaceOrder>
{
    private readonly IOrderRequestLog _log;

    public RecordOrderRequest(IOrderRequestLog log) => _log = log;

    public Task PreHandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
        => _log.RecordPlacementAsync(command.CustomerId, command.TotalAmount, cancellationToken);
}

public sealed record OrderSubmitted(Guid OrderId);

public sealed class PublishOrderSubmitted : ICommandPostHandler<PlaceOrder, Guid>
{
    private readonly IEventMediator _events;

    public PublishOrderSubmitted(IEventMediator events) => _events = events;

    public async Task PostHandleAsync(PlaceOrder command, Guid orderId, CancellationToken cancellationToken = default)
    {
        await _events.PublishAsync(new OrderSubmitted(orderId), cancellationToken: cancellationToken);
    }
}
```

A failed validation reaches the caller as `LiteBusMessageInvalidException` carrying every failure. See [The Handler Pipeline](https://litebus.io/docs/mediation/pipeline) and [Validation and Inbound Parsing](https://litebus.io/docs/mediation/validation).

### Guards

A guard decides whether the work happens at all, for example when payment depends on the loaded order state:

```csharp
public sealed record ApplyPayment(Guid PaymentId, Guid OrderId, decimal Amount) : ICommand;

public interface IOrderLookup
{
    Task<bool> IsAwaitingPaymentAsync(Guid orderId, CancellationToken cancellationToken);
}

public sealed class ApplyPaymentGuard : ICommandGuard<ApplyPayment>
{
    private readonly IOrderLookup _orders;

    public ApplyPaymentGuard(IOrderLookup orders) => _orders = orders;

    public async Task<Verdict> DecideAsync(ApplyPayment command, CancellationToken cancellationToken = default)
    {
        var awaiting = await _orders.IsAwaitingPaymentAsync(command.OrderId, cancellationToken);

        return awaiting
            ? Verdict.Allow
            : Verdict.Deny("the order is not awaiting payment", code: "orders.not-awaiting-payment");
    }
}
```

See [Decisions and Refusals](https://litebus.io/docs/mediation/decisions-and-refusals).

### One Handler for Many Messages

A handler for a base type or interface runs for every message that implements it. An open generic handler runs for every message of its kind:

```csharp
public interface IAuditableCommand : ICommand
{
    Guid ActorId { get; }
}

public interface IActivityLog
{
    Task RecordAsync(string messageType, CancellationToken cancellationToken);
}

public sealed class AuditPreHandler : ICommandPreHandler<IAuditableCommand>
{
    private readonly IActivityLog _log;

    public AuditPreHandler(IActivityLog log) => _log = log;

    public Task PreHandleAsync(IAuditableCommand command, CancellationToken cancellationToken = default)
        => _log.RecordAsync(command.GetType().Name, cancellationToken);
}

public sealed class LoggingPreHandler<TCommand> : ICommandPreHandler<TCommand>
    where TCommand : ICommand
{
    private readonly IActivityLog _log;

    public LoggingPreHandler(IActivityLog log) => _log = log;

    public Task PreHandleAsync(TCommand command, CancellationToken cancellationToken = default)
        => _log.RecordAsync(typeof(TCommand).Name, cancellationToken);
}
```

See [Routing, Filtering, and Generic Handlers](https://litebus.io/docs/mediation/routing-and-dispatch).

### Handlers Selected by Tag

Untagged handlers run for every call. Tagged handlers run only when the caller names their tag:

```csharp
[HandlerTag("PublicAPI")]
public sealed class RecordPublicOrderRequest : ICommandPreHandler<PlaceOrder>
{
    private readonly IOrderRequestLog _log;

    public RecordPublicOrderRequest(IOrderRequestLog log) => _log = log;

    public Task PreHandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
        => _log.RecordPlacementAsync(command.CustomerId, command.TotalAmount, cancellationToken);
}

await commandMediator.SendAsync(new PlaceOrder(customerId, 149.99m), "PublicAPI", cancellationToken);
```

See [Routing, Filtering, and Generic Handlers](https://litebus.io/docs/mediation/routing-and-dispatch).

### Idempotent Commands

A repeated `PaymentId` is answered from the store instead of running the handler again:

```csharp
public sealed class ApplyPaymentIdempotency : IIdempotencyDefinition<ApplyPayment>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<ApplyPayment>(command => command.PaymentId.ToString());
}

liteBus.AddCommands(commands =>
{
    commands.RegisterFromAssembly(typeof(Program).Assembly);
    commands.EnableIdempotency();
    commands.UsePostgreSqlIdempotencyStore(postgres => postgres.UseDataSource(dataSource));
});
```

See [Command Idempotency](https://litebus.io/docs/policies/idempotency).

### Transactional Outbox

Store an event beside your data and publish it to the broker after the commit:

```bash
dotnet add package LiteBus.Outbox.Storage.PostgreSql
dotnet add package LiteBus.Outbox.Dispatch.Amqp
```

```csharp
liteBus.AddAmqpTransport(new AmqpConnectionOptions { Uri = new Uri(amqpConnectionString) });

liteBus.AddOutbox(outbox =>
{
    outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
    outbox.UsePostgreSqlStorage(postgres => postgres.UseDataSource(dataSource));
    outbox.UseAmqpDispatch(amqp => amqp.DefaultDestination = "orders.events.submitted");
    outbox.EnableOutboxProcessor();
});

await outbox.EnqueueAsync(new OrderSubmitted(orderId), cancellationToken);
```

See [Transactional Outbox](https://litebus.io/docs/durable-messaging/outbox), [Durable Inbox](https://litebus.io/docs/durable-messaging/inbox), [Sagas](https://litebus.io/docs/durable-messaging/sagas), and [Transactional Writes](https://litebus.io/docs/durable-messaging/transactional-writes).

## Packages

LiteBus ships as 121 packages, one per concern, so a service installs only what it runs. A Kafka service never references the RabbitMQ client, and an in-memory test host never references Npgsql.

### Mediation

| Package | Provides |
| --- | --- |
| `LiteBus.Commands` | Command mediator, handlers, and pipeline |
| `LiteBus.Queries` | Query and stream query mediator |
| `LiteBus.Events` | Event mediator with multiple handlers |
| `LiteBus.Messaging` | Shared pipeline, registry, and execution context |
| `LiteBus.Commands.Recurring` | Commands sent on a schedule |
| `LiteBus` | Commands, queries, events, inbox, outbox, and auditing core in one reference |

### Storage

Five store families cover every durable concern. Packages follow the pattern `LiteBus.Inbox.Storage.PostgreSql`, `LiteBus.Outbox.Storage.EntityFrameworkCore`, `LiteBus.Outbox.Storage.Marten`, `LiteBus.Saga.Storage.PostgreSql`, `LiteBus.Commands.Storage.PostgreSql`, `LiteBus.Commands.Storage.Marten`, and `LiteBus.Commands.Recurring.Storage.PostgreSql`. The EF Core plus SQLite bridge is `LiteBus.Storage.EntityFrameworkCore.Sqlite`.

PostgreSQL, SQLite, and Entity Framework Core cover inbox, outbox, saga, command idempotency, and recurring leases. Marten covers outbox, saga, and command idempotency in its own packages. In-memory covers inbox, outbox, and saga for tests, with command idempotency support for tests.

Auditing storage follows the same pattern per technology: `LiteBus.Auditing.Storage.PostgreSql`, `LiteBus.Auditing.Storage.EntityFrameworkCore`, `LiteBus.Auditing.Storage.Marten`, and `LiteBus.Auditing.Storage.Sqlite`. Projection storage ships for Entity Framework Core (`LiteBus.Projections.Storage.EntityFrameworkCore`) and Marten (`LiteBus.Projections.Storage.Marten`).

### Brokers

RabbitMQ, Kafka, AWS SQS, Azure Service Bus, and in-memory each ship a transport package plus outbox dispatch, inbox dispatch, and inbox ingress packages. In-process dispatch runs in the application process and needs no broker package.

Packages follow the pattern `LiteBus.Transport.Kafka`, `LiteBus.Outbox.Dispatch.Kafka`, `LiteBus.Inbox.Dispatch.Kafka`, and `LiteBus.Inbox.Ingress.Kafka`. Outbox dispatch publishes stored events to the broker, inbox dispatch runs stored commands through it, and inbox ingress accepts commands consumed from it. In-process dispatch needs no broker package.

### Durable Messaging Core

`LiteBus.Inbox`, `LiteBus.Outbox`, `LiteBus.Saga`, `LiteBus.Saga.InboxIntegration`, `LiteBus.Saga.OutboxIntegration`, `LiteBus.Projections`, `LiteBus.Inbox.Dispatch`, `LiteBus.Outbox.Dispatch`, `LiteBus.Inbox.Ingress`, `LiteBus.Transport`, `LiteBus.Storage.PostgreSql`, `LiteBus.Storage.EntityFrameworkCore`, `LiteBus.Storage.Sqlite`, `LiteBus.Storage.EntityFrameworkCore.Sqlite`

### Containers and Hosting

| Package | Provides |
| --- | --- |
| `LiteBus.Extensions.Microsoft.DependencyInjection` | Commands, queries, events, and messaging for Microsoft DI in one reference |
| `LiteBus.Commands.Extensions.Autofac`, `.Queries`, `.Events`, `.Messaging`, `.Runtime`, `.Auditing` | The same modules for Autofac |
| `LiteBus.Runtime.Extensions.Microsoft.Hosting`, `LiteBus.Runtime.Extensions.Autofac.Hosting` | Startup tasks and background processors on the Generic Host |
| `LiteBus.Extensions.Diagnostics.HealthChecks` | ASP.NET Core health checks backed by LiteBus diagnostic probes |
| `LiteBus.Extensions.AspNetCore` | Management endpoints and HTTP idempotency keys |

### Observability

`LiteBus.Messaging.Extensions.OpenTelemetry`, `LiteBus.Inbox.Extensions.OpenTelemetry`, `LiteBus.Outbox.Extensions.OpenTelemetry`, `LiteBus.Auditing.Extensions.OpenTelemetry`, `LiteBus.Transport.Extensions.OpenTelemetry`, `LiteBus.Saga.Extensions.OpenTelemetry`, and `LiteBus.Transport.Amqp.Extensions.OpenTelemetry` register traces and metrics for mediation, processors, brokers, and sagas.

### Tooling

| Package | Provides |
| --- | --- |
| `LiteBus.Analyzers` | Compile-time checks for registration and configuration mistakes |
| `LiteBus.Testing.Mediation` | Command, query, and event mediator doubles |
| `LiteBus.Testing.DurableMessaging` | Inbox, outbox, processor, and in-memory host helpers |
| `LiteBus.Testing.Hosting`, `LiteBus.Testing.Transport`, `LiteBus.Testing.Projections`, `LiteBus.Testing`, `LiteBus.Transport.Testing` | Host lifecycle helpers, publisher doubles, projection assertions, test clocks, and conformance helpers |

Each module also has an `*.Abstractions` package for libraries that reference contracts only. The [Package and Feature Index](https://litebus.io/docs/reference/packages) maps every feature to its package and lists what each package references.

## Documentation

- [Getting Started](https://litebus.io/docs/getting-started) and the [Cheat Sheet](https://litebus.io/docs/getting-started/cheat-sheet)
- [The Handler Pipeline](https://litebus.io/docs/mediation/pipeline) and [Decisions and Refusals](https://litebus.io/docs/mediation/decisions-and-refusals)
- [Durable Messaging](https://litebus.io/docs/durable-messaging), [Operations](https://litebus.io/docs/operations), and [Testing](https://litebus.io/docs/testing)
- [Migrating from MediatR](https://litebus.io/docs/getting-started/from-mediatr) and the [Migration Guide v8](https://litebus.io/docs/migration/v8)
- [Changelog](https://github.com/litenova/LiteBus/blob/main/Changelog.md)

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](https://github.com/litenova/LiteBus/blob/main/CONTRIBUTING.md) for the workflow and build steps, and the [AI Use Policy](https://github.com/litenova/LiteBus/blob/main/AI_POLICY.md) if you use generative AI tools.

## Support

Ask questions in [GitHub Discussions](https://github.com/litenova/LiteBus/discussions) and report bugs in [GitHub Issues](https://github.com/litenova/LiteBus/issues). See [SUPPORT.md](https://github.com/litenova/LiteBus/blob/main/SUPPORT.md) for what to include.

## Security

Report vulnerabilities privately as described in [SECURITY.md](https://github.com/litenova/LiteBus/blob/main/SECURITY.md), not in a public issue.

## License

LiteBus is licensed under the [MIT License](https://github.com/litenova/LiteBus/blob/main/LICENSE).
