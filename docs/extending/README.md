# Extending LiteBus

You extend LiteBus with custom modules, mediation strategies, storage roles, and dispatchers through the same contracts the shipped modules use. This page builds a shipment-notification module, then covers custom strategies, store ports, dispatcher ports, and the contract suites that prove them.

Prerequisites: [Getting Started](../getting-started/README.md) for composition and [Core Mediation](../mediation/README.md) for pipeline stages and strategies.

## Why and When to Use

The shipped modules cover commands, queries, events, durable inbox and outbox delivery, sagas, projections, and recurring commands, with storage and dispatch packages for the supported databases and brokers. You extend LiteBus when a message kind needs mediation semantics of its own, when main-handler execution differs from the shipped single-handler and broadcast strategies, or when no shipped adapter covers your database or destination.

Do not extend first. Prefer a shipped handler, pipeline stage, policy, declaration, storage package, or dispatch package when one expresses the behavior. Add a custom module only for a new message axis, a custom strategy only when stage composition cannot produce the execution order, a custom store only when no shipped adapter targets your technology, and a custom dispatcher only when no shipped dispatch package reaches your destination. Each extension point below names the shipped alternative it replaces.

## Extension Points at a Glance

| Extension point | Use it when | Contracts |
| --- | --- | --- |
| Custom module | A message kind needs its own mediator | `IModule`, `ICompositeModule`, `IRequires<T>` |
| Custom strategy | Main-handler execution differs from shipped strategies | `IMessageMediationStrategy<TMessage, TMessageResult>` |
| Custom resolution | Handler matching needs a rule beyond type assignment | `IMessageResolveStrategy` |
| Custom store | No shipped adapter targets your database | Inbox, outbox, and saga store roles |
| Custom dispatcher | No shipped dispatch package reaches your destination | `IInboxDispatcher`, `IOutboxDispatcher` |
| Custom transport | A broker SDK has no LiteBus adapter yet | `ITransportPublisher`, `IMessageConsumer` |

## Build a Custom Module

A custom module introduces a message type with its own contracts and mediation logic, composed through `ILiteBusBuilder` like the shipped modules. The example on this page builds a shipment-notification axis for an order system: dispatchers publish `ShipmentDispatched` messages, and warehouse, carrier, and customer handlers react through one axis mediator instead of the event axis, because fulfillment treats the notification as a broadcast with its own handler contract.

### Define the Module Contracts

Define the message contract, the handler contract, and the mediator contract in an abstractions package that depends only on messaging contracts. A semantic abstraction describes messages and handlers only, so registration-only marker interfaces stay out of domain contracts.

```csharp
public interface IShipmentNotification
{
}

public interface IShipmentNotificationHandler<in TNotification> : IAsyncMessageHandler<TNotification>
    where TNotification : IShipmentNotification
{
}

public interface IShipmentNotificationMediator
{
    Task SendAsync<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : IShipmentNotification;
}

public sealed record ShipmentDispatched(Guid OrderId, string TrackingNumber) : IShipmentNotification;
```

### Implement the Mediator on IMessageMediator

Build a custom mediator on `IMessageMediator` and delegate the pipeline to it with a `MessageMediationRequest<TMessage, TMessageResult>` that carries the strategy, resolve strategy, tags, items, identity, and cause. Pass `CancellationToken` to `Mediate`, never inside the request. Broadcast notifications follow the shipped event mediator shape: an `AsyncBroadcastMediationStrategy<TNotification>` over an `EventMediationSettings` instance, resolved with `ActualTypeOrFirstAssignableTypeMessageResolveStrategy`.

```csharp
internal sealed class ShipmentNotificationMediator : IShipmentNotificationMediator
{
    private readonly IMessageMediator _messageMediator;

    public ShipmentNotificationMediator(IMessageMediator messageMediator)
    {
        _messageMediator = messageMediator;
    }

    public Task SendAsync<TNotification>(TNotification notification, CancellationToken cancellationToken = default)
        where TNotification : IShipmentNotification
    {
        var request = new MessageMediationRequest<TNotification, Task>
        {
            MessageMediationStrategy = new AsyncBroadcastMediationStrategy<TNotification>(new EventMediationSettings()),
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            Tags = [],
        };

        return _messageMediator.Mediate(notification, request, cancellationToken);
    }
}
```

### Implement the Builder

The module builder validates registrations and writes them to the `IMessageRegistry` the module configuration provides. Model validation on the shipped builders: reject a type that is neither a notification nor a notification handler with `LiteBusNotSupportedException`, and register every accepted type by its concrete type.

```csharp
public sealed class ShipmentNotificationModuleBuilder
{
    private readonly IMessageRegistry _messageRegistry;

    public ShipmentNotificationModuleBuilder(IMessageRegistry messageRegistry)
    {
        _messageRegistry = messageRegistry;
    }

    public ShipmentNotificationModuleBuilder Register<T>()
    {
        var type = typeof(T);
        var isNotification = typeof(IShipmentNotification).IsAssignableFrom(type);
        var isHandler = false;

        foreach (var candidate in type.GetInterfaces())
        {
            if (candidate.IsGenericType && candidate.GetGenericTypeDefinition() == typeof(IShipmentNotificationHandler<>))
            {
                isHandler = true;
                break;
            }
        }

        if (!isNotification && !isHandler)
        {
            throw new LiteBusNotSupportedException($"Type '{type}' is not a shipment notification or shipment notification handler.");
        }

        _messageRegistry.Register(type);
        return this;
    }
}
```

### Implement the Module and Register It

`IModule.Build` runs during the build phase, after child modules are declared and after every module this one requires. `IRequires<MessageModule>` declares that dependency as a marker interface with no members, so the registry builds the messaging module first and the graph validation runs after your registration callback, independent of declaration order. Implement one `IRequires<TModule>` per required module, and cycles fail composition. `Build` reads the live registry with `GetContext<IMessageRegistry>()`, runs every accumulated builder action, and registers the module services with the `IDependencyRegistry`. Register a startup task, background service, or diagnostic check through the matching `IModuleConfiguration` manifest method instead of registering host framework types directly.

```csharp
internal sealed class ShipmentNotificationModule : IModule, IRequires<MessageModule>
{
    private readonly List<Action<ShipmentNotificationModuleBuilder>> _builderActions = [];

    public ShipmentNotificationModule(Action<ShipmentNotificationModuleBuilder> builderAction)
    {
        _builderActions.Add(builderAction);
    }

    internal void Configure(Action<ShipmentNotificationModuleBuilder> builderAction)
    {
        _builderActions.Add(builderAction);
    }

    public void Build(IModuleConfiguration configuration)
    {
        var messageRegistry = configuration.GetContext<IMessageRegistry>();
        var builder = new ShipmentNotificationModuleBuilder(messageRegistry);

        foreach (var builderAction in _builderActions)
        {
            builderAction(builder);
        }

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IShipmentNotificationMediator),
            typeof(ShipmentNotificationMediator)));
    }
}
```

The registration extension follows the shipped pattern: find an existing module of the same type and configure it again, so several application modules can add to one composition, and register a new module only when none exists. Registering the same module type twice bypasses that check and fails composition.

```csharp
public static class ShipmentNotificationModuleExtensions
{
    public static ILiteBusBuilder AddShipmentNotifications(
        this ILiteBusBuilder builder,
        Action<ShipmentNotificationModuleBuilder> builderAction)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(builderAction);

        var existing = builder.Modules.Find<ShipmentNotificationModule>();
        if (existing is null)
        {
            builder.Modules.Register(new ShipmentNotificationModule(builderAction));
        }
        else
        {
            existing.Configure(builderAction);
        }

        return builder;
    }
}

private static void ConfigureShipmentNotifications(ShipmentNotificationModuleBuilder notifications)
{
    notifications
        .Register<ShipmentDispatched>()
        .Register<NotifyWarehouseOfShipment>();
}

services.AddLiteBus(builder =>
{
    builder.AddMessaging(messaging => { });
    builder.AddShipmentNotifications(ConfigureShipmentNotifications);
});
```

### Compose Children with ICompositeModule

Modules with sub-modules implement `ICompositeModule`. The registry calls `DeclareChildren` during `Register`, before any `Build`, and the builder action runs inside `DeclareChildren` so every child is known before the graph freezes. A builder that declares children defers its registrations, because the live message and contract registries do not exist yet during declaration. Queued contracts apply first and queued registrations apply in `Build`, after every source of registrations has run, including conditional enablement. `Build` then registers core services only and never registers children again. `BuildOrder` defaults to `ParentFirst` and controls whether the parent or its children build first. Model a composite module on `CommandModule` and `OutboxModule`, which collect child modules from their builders and declare each collected child during `DeclareChildren`.

```csharp
public sealed class FulfillmentModuleBuilder
{
    private readonly List<IModule> _children = [];
    private readonly List<Type> _registrations = [];

    public FulfillmentModuleBuilder Register<T>()
    {
        _registrations.Add(typeof(T));
        return this;
    }

    public FulfillmentModuleBuilder UseInMemoryStorage()
    {
        _children.Add(new FulfillmentInMemoryStorageModule());
        return this;
    }

    internal IReadOnlyList<IModule> CollectSubModules()
    {
        return _children;
    }

    internal void ApplyRegistrations(IMessageRegistry messageRegistry)
    {
        foreach (var type in _registrations)
        {
            messageRegistry.Register(type);
        }
    }
}

public sealed class FulfillmentModule : ICompositeModule, IRequires<MessageModule>
{
    private readonly Action<FulfillmentModuleBuilder> _builderAction;
    private FulfillmentModuleBuilder? _moduleBuilder;

    public FulfillmentModule(Action<FulfillmentModuleBuilder> builderAction)
    {
        _builderAction = builderAction;
    }

    public void DeclareChildren(Action<IModule> registerChild)
    {
        ArgumentNullException.ThrowIfNull(registerChild);

        _moduleBuilder = new FulfillmentModuleBuilder();
        _builderAction(_moduleBuilder);

        foreach (var child in _moduleBuilder.CollectSubModules())
        {
            registerChild(child);
        }
    }

    public void Build(IModuleConfiguration configuration)
    {
        var moduleBuilder = _moduleBuilder ?? throw new InvalidOperationException(
            "FulfillmentModule.Build ran before DeclareChildren. Register the module through the module registry.");

        moduleBuilder.ApplyRegistrations(configuration.GetContext<IMessageRegistry>());
    }
}
```

Register storage, dispatch, and ingress children inside the parent builder with `Use*` extensions, and register the parent through its own `Add*` extension. Do not register child modules through top-level registry shortcuts that bypass the parent builder. A feature layered on a shipped axis registers its child through that axis builder instead of composing a parallel module graph.

## Customize Mediation Strategies and Resolution

A mediation strategy decides how pre-stage, main, post, error, and completion handlers run for one message type. Implement `IMessageMediationStrategy<TMessage, TMessageResult>` when that execution itself differs, such as retrying the main handler invocation or broadcasting to several handlers. Compose the stages through the `MessageContextExtensions` runners in `LiteBus.Messaging` so stage order, refusal handling, and completion guarantees match the shipped strategies: `RunAsyncPreStages` runs guards, validators, shortcuts, and pre-handlers in fixed order and returns the decision a stopping stage produced, `RunAsyncPostHandlers` runs post-handlers in registration order, `RunAsyncErrorHandlers` offers a fault to error handlers and rethrows it through the captured exception when none recovers, and the full `RunAsyncCompletionHandlers` overload reports the outcome, failure, reason, code, and duration the strategy tracked. A custom strategy is a request input on the mediator that uses it, never a container registration.

The retry strategy below wraps only the main handler invocation. Pre-stage refusals still stop the pipeline before any attempt, post-handlers run only after a successful attempt, error handlers see the final fault when every attempt fails, and completion handlers run on every path through the `finally` block. Retrying repeats handler side effects, so retry only handlers that tolerate repetition, and prefer processor retry options for inbox and outbox delivery, where the store records visibility and dead-letter state between attempts.

```csharp
public sealed class RetryingShipmentStrategy<TMessage> : IMessageMediationStrategy<TMessage, Task>
    where TMessage : notnull
{
    private readonly int _maxAttempts;

    public RetryingShipmentStrategy(int maxAttempts = 3)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxAttempts, 1);
        _maxAttempts = maxAttempts;
    }

    public async Task Mediate(TMessage message, IMessageDependencies messageDependencies, IExecutionContext executionContext)
    {
        var startedAt = Stopwatch.GetTimestamp();
        var outcome = MediationOutcome.Succeeded;
        Exception? failure = null;
        string? reason = null;
        string? code = null;

        try
        {
            var decision = await messageDependencies.RunAsyncPreStages(message, executionContext.CancellationToken).ConfigureAwait(false);
            if (decision.StopsPipeline)
            {
                outcome = decision.Outcome;
                reason = decision.Reason;
                code = decision.Code;

                if (decision.IsRefusal)
                {
                    var refusal = decision.CreateRefusalException(message.GetType());
                    failure = refusal;
                    throw refusal;
                }

                return;
            }

            var handler = ResolveSingleHandler(messageDependencies, message.GetType());
            var succeeded = false;

            for (var attempt = 1; attempt <= _maxAttempts; attempt++)
            {
                try
                {
                    await handler.HandleAsync(message, executionContext.CancellationToken).ConfigureAwait(false);
                    succeeded = true;
                    break;
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception) when (attempt < _maxAttempts)
                {
                    await Task.Delay(TimeSpan.FromMilliseconds(100 * attempt), executionContext.CancellationToken).ConfigureAwait(false);
                }
                catch (Exception error)
                {
                    outcome = MediationOutcome.Failed;
                    await messageDependencies.RunAsyncErrorHandlers(message, null, error, executionContext).ConfigureAwait(false);
                    failure = null;
                }
            }

            if (succeeded)
            {
                await messageDependencies.RunAsyncPostHandlers(message, null, executionContext.CancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException canceled)
        {
            outcome = MediationOutcome.Canceled;
            failure = canceled;
            throw;
        }
        finally
        {
            await messageDependencies.RunAsyncCompletionHandlers(
                message,
                executionContext,
                outcome,
                failure,
                reason,
                code,
                null,
                Stopwatch.GetElapsedTime(startedAt)).ConfigureAwait(false);
        }
    }

    private static IAsyncMessageHandler<TMessage> ResolveSingleHandler(IMessageDependencies messageDependencies, Type messageType)
    {
        var handlers = new List<IAsyncMessageHandler<TMessage>>();

        foreach (var candidate in messageDependencies.MainHandlers)
        {
            handlers.Add((IAsyncMessageHandler<TMessage>)candidate.Handler.Value);
        }

        if (handlers.Count == 0)
        {
            foreach (var candidate in messageDependencies.IndirectMainHandlers)
            {
                handlers.Add((IAsyncMessageHandler<TMessage>)candidate.Handler.Value);
            }
        }

        if (handlers.Count == 0)
        {
            throw new NoHandlerFoundException(messageType);
        }

        if (handlers.Count > 1)
        {
            throw new InvalidOperationException($"Message type '{messageType.FullName}' has more than one main handler. A retrying strategy requires exactly one.");
        }

        return handlers[0];
    }
}
```

Pass the strategy in the `MessageMediationRequest` from the mediator that owns the axis, as the shipment-notification mediator does with its broadcast strategy. A result-producing axis implements `IMessageMediationStrategy<TMessage, Task<TMessageResult>>` instead and returns the handler result through the same stage runners. Routing, tags, handler predicates, and generic handlers are covered in [Routing, Filtering, and Generic Handlers](../mediation/routing-and-dispatch.md).

Handler matching is a separate request input. Implement `IMessageResolveStrategy` when the shipped exact-type-then-assignable rule cannot express the matching, such as versioned handler selection, and return the matching `IMessageDescriptor` from `Find` or `null` when no registered type matches. The default `ActualTypeOrFirstAssignableTypeMessageResolveStrategy` covers exact matches first and then the most derived assignable registration, so a custom resolve strategy needs a rule the default cannot state. Direct mediation through `IMessageMediator` is covered in [Direct Message Mediation](../mediation/direct-mediation.md).

## Implement Custom Storage Ports

Storage is a set of narrow roles, so acceptance code, the leasing processor, and result recording each depend on a minimal surface. You implement the roles and let callers use the envelope factories with the store-bound transactional writers, or expose `ITransactionalInboxStore` and `ITransactionalOutboxStore` implementations that write inside the caller's transaction without committing independently, as covered in [Transactional Writes](../durable-messaging/transactional-writes.md). You do not reimplement contract resolution or serialization: the writer receives envelopes with identifier, contract name and version, payload, visibility, idempotency key, and tracing metadata already assigned. A single class implementing every role against one table is the shipped pattern, and acceptance code never depends on leasing or completion roles.

| Inbox role | Used by | Responsibility |
| --- | --- | --- |
| `IInboxStore` | `IInbox.AcceptAsync` | Append a pending envelope |
| `IInboxLeaseStore` | `IInboxProcessor` | Atomically claim due envelopes for one worker |
| `IInboxStateWriter` | `IInboxProcessor` | Persist completed, retry, and dead-letter outcomes |

| Outbox role | Used by | Responsibility |
| --- | --- | --- |
| `IOutboxStore` | `IOutbox.EnqueueAsync` | Append a pending envelope |
| `IOutboxLeaseStore` | `IOutboxProcessor` | Atomically claim due envelopes for one worker |
| `IOutboxStateWriter` | `IOutboxProcessor` | Persist published, retry, and dead-letter outcomes |

| Saga role | Used by | Responsibility |
| --- | --- | --- |
| `ISagaStore` | Saga orchestrator | Load, save, complete, query, and purge saga state by correlation |

Complete inbox and outbox compositions also resolve dead-letter, retention, diagnostics, message-query, and purge roles, plus the composite processing and operations roles that combine them, so a shipped adapter implements the full role set on its store class. An outbox store may additionally implement `IOutboxTargetedLeaseStore` when immediate dispatch leases envelopes by identifier. Saga state persists with optimistic concurrency: a save against a stale expected version throws `SagaConcurrencyException`, and completion records the final state and the completed status in one write.

Your store implementation must hold these guarantees, which the contract suites in the proof section verify:

- Idempotent append returns the existing row for a repeated idempotency key or message identifier instead of inserting a second row.
- Atomic lease means two workers never hold the same row at once, and a monotonic generation on every acquisition fences renewal and terminal persistence to the owning worker and generation.
- Lease release through `ILeaseRenewable.ReleaseLeaseAsync` returns the row to `Pending`, or to `Failed` when it already carries an error, with the lease cleared, `AttemptCount` decremented, and visibility unchanged.
- Authoritative clock means a relational store calculates eligibility and expiry from database time, except that an explicit non-system `TimeProvider` governs visibility, expiry, and renewal when one is supplied, such as a fake clock in tests.
- Terminal persistence returns an explicit outcome from `PersistAsync` when the lease is lost, so the processor never records success for a row another worker now owns.

Register every role from your storage module through the `IDependencyRegistry`, with one shared store instance when the roles share a table. Compose the storage module as a child inside the axis builder, next to the shipped `UseInMemoryStorage()` and provider-specific storage extensions.

```csharp
internal sealed class CustomOutboxStorageModule : IModule
{
    public void Build(IModuleConfiguration configuration)
    {
        var store = new CustomOutboxStore();

        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IOutboxStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IOutboxLeaseStore), store));
        configuration.DependencyRegistry.Register(new DependencyDescriptor(typeof(IOutboxStateWriter), store));
    }
}
```

## Implement Custom Dispatcher Ports

A dispatcher executes or publishes one leased envelope after a store lease records the claim. `IInboxDispatcher.DispatchAsync` receives the leased `InboxEnvelope` and executes it, while `IOutboxDispatcher.DispatchAsync` receives the leased `OutboxEnvelope` and publishes it to the destination. The outbox delivery-kind overload names the path that started the dispatch and delegates to the single-argument overload by default, so implement the single-argument overload and override the kind overload only when the delivery path changes behavior, as the in-process dispatcher does when it stamps the kind into the reaction dispatch context. Throw when dispatch fails, because the processor records retry or dead-letter state from the exception. A dispatcher resolves the contract and deserializes the payload when its destination needs the CLR message instance.

Register the dispatcher through a dispatcher module composed into the axis builder. `IInboxDispatcherModule` and `IOutboxDispatcherModule` extend `IModule`, and the axis builders accept them through `RegisterDispatcher` next to the shipped `UseInProcessDispatch()` and broker `Use*Dispatch()` extensions. Register exactly one dispatcher module per axis in a composition. Shipped dispatch selection, root transport registration, and per-broker packages are covered in [Broker Transports](../integrations/transports/README.md).

```csharp
internal sealed class CustomOutboxDispatcher : IOutboxDispatcher
{
    private readonly IOrderDestinationPublisher _publisher;

    public CustomOutboxDispatcher(IOrderDestinationPublisher publisher)
    {
        _publisher = publisher;
    }

    public Task DispatchAsync(OutboxEnvelope message, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return _publisher.PublishAsync(message, cancellationToken);
    }
}

internal sealed class CustomOutboxDispatchModule : IOutboxDispatcherModule
{
    public void Build(IModuleConfiguration configuration)
    {
        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxDispatcher),
            typeof(CustomOutboxDispatcher)));
    }
}

private static void ConfigureOutbox(OutboxModuleBuilder outbox)
{
    outbox.Contracts.Register<OrderSubmitted>("orders.order-submitted", 1);
    outbox.UseInMemoryStorage();
    outbox.RegisterDispatcher(new CustomOutboxDispatchModule());
}
```

The inbox axis follows the same shape with `IInboxDispatcher`, `IInboxDispatcherModule`, and `InboxModuleBuilder.RegisterDispatcher`. A transport dispatcher publishes through `ITransportPublisher` from a transport package, so a custom broker needs a transport adapter beside the dispatcher module, and the transport contract suite in the next section proves that adapter.

## Prove Custom Stores and Transports

### Prove a Store with LiteBus.Storage.Testing

Reference `LiteBus.Storage.Testing` from your adapter test project and derive one concrete xUnit class per store. Return a fresh store built for one test from `CreateStore`, with the same instance supplied for every role it implements. The inherited suites cover append and batch append, idempotent duplicates, lease claim, renewal, expiry, and release, visibility, retry, terminal persistence, dead-letter replay, query, purge, retention, diagnostics, schema reads, cancellation, and explicit-clock behavior for stores that honor a supplied `TimeProvider`. Override `UsesDatabaseClock` to `false` when your store evaluates lease expiry against caller timestamps, so expiry tests reclaim with an advanced timestamp and no real-time wait.

```csharp
public sealed class CustomInboxStoreContractTests : InboxStoreContractTests
{
    protected override InboxStoreContractRoles CreateStore()
    {
        var store = new CustomInboxStore();

        return new InboxStoreContractRoles(
            Writer: store,
            LeaseStore: store,
            StateWriter: store,
            DeadLetterStore: store,
            RetentionStore: store,
            DiagnosticsStore: store,
            MessageQuery: store,
            PurgeStore: store);
    }

    protected override bool UsesDatabaseClock
    {
        get { return false; }
    }
}
```

The outbox suite follows the same shape: derive from `OutboxStoreContractTests` and return one `OutboxStoreContracts` built from your store instance with named arguments for the writer, lease, state writer, dead-letter, retention, diagnostics, message query, and purge roles.

### Prove a Transport with LiteBus.Transport.Testing

Reference `LiteBus.Transport.Testing` from your transport test project and derive one concrete xUnit class per adapter. Return an isolated `TransportContractContext` from `CreateContextAsync` for every scenario, where the context supplies the publisher, consumer, consumer options, publish destination, optional publish route, and one cleanup callback that stops and releases every resource the context created. The scenario name is broker-safe and belongs in the destination so parallel scenarios never share a queue or topic. The inherited suite verifies that payload bytes and LiteBus headers survive a publish-consume round trip, that returning a delivery to the queue causes redelivery before acceptance, and that a publisher observes cancellation requested before publication begins.

```csharp
public sealed class CustomTransportContractTests : TransportContractTests
{
    protected override ValueTask<TransportContractContext> CreateContextAsync(string scenario)
    {
        var broker = new CustomBroker();
        var consumer = new CustomConsumer(broker);
        var publisher = new CustomPublisher(broker);
        var destination = "orders-" + scenario + "-" + Guid.NewGuid().ToString("N");

        return ValueTask.FromResult(new TransportContractContext(
            publisher,
            consumer,
            new TransportConsumerOptions { Destination = destination },
            destination,
            consumer.DisposeAsync));
    }
}
```

Contract suites prove one role or transport in isolation. Also prove the composed axis end to end: register your store roles and dispatcher module in a host, accept or enqueue an order message, drive the processor, and assert stored state and destination observations with the deterministic helpers in [Testing](../testing/README.md). Run broker-backed suites against the real broker in CI, with an isolated destination per scenario.

## Next

- [Testing](../testing/README.md): deterministic helpers for proving the modules and adapters on this page.
- [Architecture Overview](../reference/architecture.md): module graph, manifest, and dependency roles behind composition.
- [Storage Adapters](../integrations/storage/README.md): shipped store packages to model a custom store on.
- [Broker Transports](../integrations/transports/README.md): shipped dispatch and ingress packages to model a custom dispatcher on.
