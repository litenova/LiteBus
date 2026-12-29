# LiteBus Cheat Sheet

You register LiteBus modules, mediate messages, and persist durable work through a fixed set of APIs. This page lists the contracts, mediators, pipeline stages, builders, and defaults you reach for daily. Each section links to the full guide for the behavior behind the call.

Prerequisites: [Getting Started](README.md).

## Message Contracts

| Contract | Role | Handler |
| --- | --- | --- |
| `ICommand` | Write, no result | `ICommandHandler<TCommand>` |
| `ICommand<T>` | Write with result | `ICommandHandler<TCommand, T>` |
| `IQuery<T>` | Read with result | `IQueryHandler<TQuery, T>` |
| `IStreamQuery<T>` | Streaming read | `IStreamQueryHandler<TQuery, T>` |
| `IEvent` | Fact for many handlers | `IEventHandler<TEvent>` |
| `IReadOnlyMessage` | Read intent for direct mediation | `IAsyncMessageHandler<TMessage, T>` |
| `IStreamMessage<T>` | Stream intent for direct mediation | Stream handler through `IMessageMediator.StreamAsync` |
| `IProducesResult<T>` | Result intent for direct mediation | `IAsyncMessageHandler<TMessage, T>` |

An event type may omit `IEvent` and stay a plain record; publish it through the generic `IEventMediator.PublishAsync<TEvent>` overload. Only `ICommand` with no result may enter the inbox. Analyzer LB1004 reports `ICommand<TResult>` at an inbox call.

## Mediators

Inject `ICommandMediator`, `IQueryMediator`, `IEventMediator`, or `IMessageMediator` for direct mediation. The `SendAsync`, `QueryAsync`, and `PublishAsync` methods throw on refusal. The `Try*` methods return a `MediationResult` instead, and faults still throw from every method. `MediationResult<T>.Map` projects a succeeded or answered value into another result type and forwards refusals unchanged.

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Mediation/OrderMediationSnippets.cs#direct-mediation-example -->
```csharp
public sealed record LookupCurrencyRate(string CurrencyCode) : IReadOnlyMessage, IProducesResult<decimal>;

public sealed record StreamExchangeRates(string BaseCurrency) : IReadOnlyMessage, IStreamMessage<decimal>;

public sealed class LookupCurrencyRateHandler : IAsyncMessageHandler<LookupCurrencyRate, decimal>
{
    public Task<decimal> HandleAsync(LookupCurrencyRate message, CancellationToken cancellationToken = default)
        => Task.FromResult(message.CurrencyCode == "EUR" ? 1.00m : 1.08m);
}

public static class DirectMediationUsage
{
    public static async Task<MediationResult<string>> QuoteAsync(
        IMessageMediator mediator,
        string currency,
        CancellationToken cancellationToken)
    {
        var result = await mediator.TryMediateAsync(new LookupCurrencyRate(currency), cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Map(rate => $"{currency}: {rate:0.00}");
    }
}
```

| Call | Returns | Refusal behavior |
| --- | --- | --- |
| `ICommandMediator.SendAsync` | Value or `Task` | Throws on denial or invalid input |
| `ICommandMediator.TrySendAsync` | `MediationResult` | Returns denial or failures as a value |
| `ICommandMediator.EvaluateAsync` | `MediationDecision` | Runs guards and validators only |
| `IQueryMediator.QueryAsync` | Query result | Throws on denial or invalid input |
| `IQueryMediator.TryQueryAsync` | `MediationResult<T>` | Returns denial or failures as a value |
| `IQueryMediator.StreamAsync` | `IAsyncEnumerable<T>` | Single enumeration; scope lives until disposed |
| `IEventMediator.PublishAsync` | `Task` | Completes with no handler unless settings require one |
| `IMessageMediator.TryMediateAsync` | `MediationResult<T>` | Direct path; project with `Map` |

Read `MediationResult<T>.IsSuccess` before `Value`. A refusal carries no value unless a refusal mapper is registered, and `HasValue` separates a produced `null` from no value. `EvaluateAsync` runs guards and validators only, so shortcuts, loaders, handlers, and completion handlers never run and no idempotency key or hold is claimed.

## Pipeline Stages

Every message runs nine stages in this order. Command interfaces appear below; `IQuery*` and `IEvent*` variants mirror them, and the generic `IMessage*` interfaces cover direct mediation.

| Stage | Command interface | Runs when |
| --- | --- | --- |
| 1. Guards | `ICommandGuard<TCommand>` | Always; first denial stops the pipeline |
| 2. Validators | `ICommandValidator<TCommand>` | After guards; collects every failure |
| 3. Shortcuts | `ICommandShortcut<TCommand, TResult>` | Answers, denies, or passes through |
| 4. Pre-handlers | `ICommandPreHandler<TCommand>` | Guards passed and no shortcut answered |
| 5. Context loaders | `ICommandContextLoader<TCommand, TContext>` | Loads `IMessageContext<TContext>` for handlers |
| 6. Main handler | `ICommandHandler<TCommand, TResult>` | Exactly one handler per command or query |
| 7. Post-handlers | `ICommandPostHandler<TCommand, TResult>` | After a successful main handler |
| 8. Error handlers | `ICommandErrorHandler<TCommand, TResult>` | On unhandled fault; may set handled result |
| 9. Completion handlers | `ICommandCompletionHandler<TCommand, TResult>` | On every ending, success or refusal |

Stage handlers register as ordinary types in the scanned assemblies. `RegisterFromAssembly` discovers guards, validators, shortcuts, pre-handlers, loaders, post-handlers, error handlers, and completion handlers with the main handlers. Read [The Handler Pipeline](../mediation/pipeline.md) for ordering rules within a stage.

## Commands Builder and Nesting Guards

Nesting is allowed by default: a handler may send another command, and one scope may send several commands. Turn on the two guards when each handler must own one unit of work with no nested send:

```csharp
builder.AddCommands(commands => commands
    .RegisterFromAssembly(assembly)
    .ForbidNestedCommands()
    .ForbidMultipleCommandsPerScope());
```

`ForbidNestedCommands()` denies a command nested anywhere under another command and throws `NestedMediationException` before the inner pipeline starts. `ForbidMultipleCommandsPerScope()` denies a second independent command in the same scope. Pair both runtime guards with the matching `.editorconfig` options (`litebus_forbid_nested_commands = true` and `litebus_forbid_multiple_commands_per_scope = true`) so the analyzers report the same patterns at build time. Read [Commands](../mediation/commands.md) for batch sending through `ICommandBatchMediator`.

## Declarations

A message definition contributes metadata through `IMessageDeclarations`: `Declare<TValue>(value)` for a typed value, `Authorized(policy)` for a required authorization policy, `AuthorizationExempt(rationale)` and `Exempt<TValue>(rationale)` for a recorded exemption, and `Refusals(...)` for the refusal codes the message can produce. Definition classes implement `IMessageDefinition<TMessage>.Describe(IMessageDeclarations)`; feature definitions such as `IIdempotencyDefinition<T>` and `IHoldDefinition<T>` supply their declaration value through one property. Attributes such as `[TenantRequired]`, `[Authorized(...)]`, and `[Audited(...)]` declare the same facts on the message type.

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Policies/OrderPolicyAndDurableSnippets.cs#policy-declarations-example -->
```csharp
[TenantRequired]
[Authorized("orders.refund")]
[Audited("orders.refunded", Category = "billing")]
public sealed record RefundOrder(Guid OrderId, decimal Amount, string Reason) : ICommand<Guid>;

public sealed class RefundOrderIdempotencyDefinition : IIdempotencyDefinition<RefundOrder>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<RefundOrder>(command => $"refund:{command.OrderId}")
            with
        { ReplayResult = true };
}

public sealed class RefundOrderHoldDefinition : IHoldDefinition<RefundOrder>
{
    public HoldDeclaration Hold =>
        HoldDeclaration.Exclusive<RefundOrder>(command => $"order:{command.OrderId}");
}
```

Composition turns policy names into evaluated policies on the messaging builder and turns audit intent into capture settings on the auditing builder:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Policies/OrderPolicyAndDurableSnippets.cs#policy-registration-example -->
```csharp
public static class OrderPolicyRegistration
{
    public static void ConfigurePolicies(ILiteBusBuilder liteBus)
    {
        liteBus.AddMessaging(messaging =>
        {
            messaging.UseTenancy();
            messaging.UseHolds();
            messaging.AddAuthorizationPolicies(policies =>
            {
                policies.Add(
                    "orders.refund",
                    MessagePolicy.All(
                        MessagePolicy.SignedIn(),
                        MessagePolicy.Permission("orders:refund"),
                        MessagePolicy.RecentSignIn(TimeSpan.FromMinutes(15))));
            });
        });

        liteBus.AddAuditing(auditing => auditing
            .Capture(AuditCapture.WithChange())
            .UseHashChain(chain => chain.CheckpointWhen(CheckpointPolicies.EveryRecords(100))));
    }
}
```

Read [Authorization](../policies/authorization.md), [Command Idempotency](../policies/idempotency.md), [Concurrency Holds](../policies/holds.md), and [Auditing](../policies/auditing.md) for the runtime behavior behind each declaration.

## Module Registration and Durable Entry Points

Register storage, dispatch, and the processor inside the inbox and outbox builders. The processor runs only when its `Enable*Processor` call appears, and each builder takes exactly one storage adapter and one dispatcher:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Policies/OrderPolicyAndDurableSnippets.cs#durable-inbox-outbox-quickstart -->
```csharp
public sealed record ProcessOrderRefund(Guid OrderId, decimal Amount, string Reason) : ICommand;

public static class DurableQuickstartRegistration
{
    public static void ConfigureDurable(ILiteBusBuilder liteBus)
    {
        liteBus.AddMessaging(_ => { });

        liteBus.AddInbox(inbox =>
        {
            inbox.Contracts.Register<ProcessOrderRefund>("orders.commands.process-refund", 1);
            inbox.UseInMemoryStorage();
            inbox.UseInProcessDispatch();
            inbox.EnableInboxProcessor();
        });

        liteBus.AddOutbox(outbox =>
        {
            outbox.Contracts.Register<OrderShipped>("orders.events.shipped", 1);
            outbox.UseInMemoryStorage();
            outbox.UseInProcessDispatch();
            outbox.EnableOutboxProcessor();
        });
    }

    public static Task<InboxReceipt<ProcessOrderRefund>> DeferRefundAsync(
        IInbox inbox,
        Guid orderId,
        decimal amount,
        string reason,
        CancellationToken cancellationToken)
    {
        return inbox.AcceptAsync(
            InboxAcceptItem<ProcessOrderRefund>.From(
                new ProcessOrderRefund(orderId, amount, reason),
                InboxAcceptMetadata.Immediate with
                {
                    Idempotency = new Idempotency.Keyed($"refund:{orderId}")
                }),
            cancellationToken);
    }
}
```

| Intent | API | Notes |
| --- | --- | --- |
| Run now | `ICommandMediator.SendAsync` | Persists nothing |
| Publish now | `IEventMediator.PublishAsync` | Persists nothing |
| Accept for later execution | `IInbox.AcceptAsync` | Receipt confirms storage only |
| Enqueue for later publication | `IOutbox.EnqueueAsync` | Receipt confirms storage only |
| Enqueue inside a transaction | `ITransactionalOutbox<TContext>.EnqueueAsync` | Commits with the domain change |

Build batched or scheduled work with `InboxAcceptItem<T>.From(message, metadata)` and `OutboxEnqueueItem<T>.From(message, metadata)`; metadata carries idempotency, visibility, identity, and trace values. Read [Durable Inbox](../durable-messaging/inbox.md) and [Transactional Outbox](../durable-messaging/outbox.md) for lease, retry, and replay behavior.

## Saga, Projections, and Recurring Commands

Enable saga support on the inbox or outbox builder and select one saga store inside the same call:

```csharp
inbox.EnableSaga(saga => saga
    .MapState<OrderSagaState>("order-saga")
    .UseInMemoryStorage());
```

Register projections and recurring commands on their own builders. A projection needs a storage adapter inside `AddProjections`; a recurring command registers with its schedule on the commands builder:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Policies/OrderPolicyAndDurableSnippets.cs#projection-and-recurring -->
```csharp
public sealed record OrderListReadModel(Guid OrderId, string Carrier, string TrackingNumber);

public sealed class OrderShipmentProjection : IProjection<OrderListReadModel, Guid, OrderShipped>
{
    public IReadOnlyList<ProjectionWrite<OrderListReadModel, Guid>> Project(OrderShipped @event) =>
    [
        new ProjectionWrite<OrderListReadModel, Guid>.Upsert(
            @event.OrderId,
            new OrderListReadModel(@event.OrderId, @event.Carrier, @event.TrackingNumber))
    ];
}

public sealed record SweepExpiredOrderHolds : ICommand;

public static class RecurringAndProjectionRegistration
{
    public static void Configure(ILiteBusBuilder liteBus)
    {
        liteBus.AddCommands(commands =>
        {
            commands.RegisterFromAssembly(typeof(SweepExpiredOrderHolds).Assembly);
            commands.AddRecurring(
                static () => new SweepExpiredOrderHolds(),
                host => host.Schedule = CronSchedules.FromExpression("*/5 * * * *", TimeZoneInfo.Utc));
        });

        liteBus.AddProjections(projections =>
        {
            projections.RegisterFromAssembly(typeof(OrderShipmentProjection).Assembly);
        });
    }
}
```

Read [Sagas](../durable-messaging/sagas.md), [Projections](../policies/projections.md), and [Recurring Commands](../policies/recurring-commands.md) for state mapping, storage choices, and schedule forms.

## Management and Health Defaults

| Setting | Default | Effect |
| --- | --- | --- |
| `FailHealthWhenNoProbes` (health check) | `true` | Degraded when the manifest holds no probes |
| `DiagnosticChecks` run limits | Built-in limits | Per-probe timeout and parallelism for both health routes |
| `AuthorizationPolicy` | None set | Management routes require any authenticated caller |
| `AllowAnonymousManagement` | Off | Set `true` for local demos only |

```csharp
builder.Services.AddHealthChecks().AddLiteBus(options =>
{
    options.FailHealthWhenNoProbes = true;
});

builder.Services.AddLiteBusManagement(options =>
{
    options.AuthorizationPolicy = "LiteBusOperator";
});

var app = builder.Build();
app.MapHealthChecks("/health");
app.AddLiteBusManagementEndpoints();
```

`LiteBusHealthCheckOptions.FailHealthWhenNoProbes` is read when the health check runs, not by the `AddLiteBus` extension method. Register authentication and the named policy before you map management endpoints. Read [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) and [Options and Defaults Reference](../operations/defaults.md) for probe registration and the full defaults table.

## Next

- [Getting Started](README.md) for the guided walkthrough behind each row.
- [The Handler Pipeline](../mediation/pipeline.md) for stage order and refusal outcomes.
- [Options and Defaults Reference](../operations/defaults.md) for every option default in one table.
- [Package and Feature Index](../reference/packages.md) for the package behind each extension.
