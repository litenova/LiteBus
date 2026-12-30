# Testing

You test LiteBus handlers, pipelines, durable processors, adapters, and projections at the level each assertion needs. This page gives you a recipe for each level, from a direct handler call with no LiteBus package to a composed host with in-memory storage and a manual clock. Every recipe uses its own registry, service provider, or store instance, so tests stay isolated when they run in parallel.

Prerequisites: [Getting Started](../getting-started/README.md) for composition and [Core Mediation](../mediation/README.md) for pipeline stages.

## Why and When to Use

A guard denial, a retry visibility window, and a saga wakeup are stage, composition, and clock questions, and a fixed sleep or a shared host answers none of them reliably. A test that boots a database container to assert one authorization decision also pays for infrastructure the assertion never touches.

Use the lightest level that can prove the assertion: direct calls for handler logic, `MediationHarness` for one message pipeline, a fresh host for registration and lifetimes, deterministic processor helpers for durable delivery, and the shared contract suites for adapters you ship. Do not use a recording mediator double to prove pipeline behavior, the harness to prove composition, or an in-memory store to prove durability or rollback.

## Choose the Level for Each Assertion

| Level | Proves | Package or type |
| --- | --- | --- |
| Handler logic | Constructor dependencies and return values | No LiteBus package |
| One message pipeline | Stages, refusals, and evaluation | `LiteBus.Testing.Mediation`, `MediationHarness` |
| Code that sends messages | Which messages a caller sent or evaluated | `TestCommandMediator`, `TestQueryMediator`, `TestEventMediator` |
| Wired host | Registration, lifetimes, and stage composition | A fresh `ServiceProvider` per test |
| Durable delivery | Accept, enqueue, lease, retry, and dead-letter | `LiteBus.Testing.DurableMessaging` |
| HTTP host | Endpoints over a real generic host | `LiteBus.Testing.Hosting`, `WebApplicationFactory` |
| Projections | Idempotent, out-of-order, and rebuilt read models | `LiteBus.Testing.Projections` |
| Custom adapters | Store and transport contract behavior | `LiteBus.Storage.Testing`, `LiteBus.Transport.Testing` |

## Isolate Every Test

Isolation is a property of how the test builds its inputs, not of the test runner. Each `MediationHarness` builds its own message registry, so registrations from one harness call never reach another. A host test builds a new `ServiceCollection` and provider per test and disposes the provider when the test ends. If you build a `MessageRegistry` by hand, create a new instance for each test case. A `WebApplicationFactory` instance gets its own registry because each `AddLiteBus` call creates the registry for that composition, so register LiteBus inside `ConfigureTestServices` for each factory. Create a new in-memory store, `ManualTimeProvider`, or `InMemoryIdempotencyStore` per test unless sharing one instance is the behavior under test.

```csharp
private static ServiceProvider BuildProvider()
{
    var services = new ServiceCollection();
    services.AddLiteBus(builder =>
    {
        builder.AddMessaging(messaging => { });
        builder.AddCommands(ConfigureCommands);
        builder.AddOutbox(ConfigureOutbox);
    });
    return services.BuildServiceProvider();
}

private static void ConfigureCommands(CommandModuleBuilder commands)
{
    commands.Register<PlaceOrderHandler>();
}

private static void ConfigureOutbox(OutboxModuleBuilder outbox)
{
    outbox.Contracts.Register<OrderSubmitted>("orders.order-submitted", 1);
    outbox.UseInMemoryStorage();
    outbox.UseInProcessDispatch();
}
```

| Setup step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Fresh provider per test | Required | Registrations and singletons leak between tests |
| Disposed provider | Required | Background loops and stores outlive the test |
| LiteBus in `ConfigureTestServices` | Required with `WebApplicationFactory` | Registrations from another factory reach this host |
| Shared store instance | Optional | Share one only when asserting on stored rows |

## Test Handler Logic Directly

Handlers receive dependencies through their constructors, so a test can construct a handler with fakes and call its handler method directly. No LiteBus package, container, or database is involved, and the same approach covers pre-handlers, post-handlers, and error handlers.

```csharp
public sealed record PlaceOrder(Guid CustomerId, decimal TotalAmount) : ICommand<Guid>;

public interface IOrderGateway
{
    Task CreateAsync(Guid orderId, Guid customerId, decimal totalAmount, CancellationToken cancellationToken);
}

public sealed class RecordingOrderGateway : IOrderGateway
{
    public decimal CreatedTotal { get; private set; }

    public Task CreateAsync(Guid orderId, Guid customerId, decimal totalAmount, CancellationToken cancellationToken)
    {
        CreatedTotal = totalAmount;
        return Task.CompletedTask;
    }
}

public sealed class PlaceOrderHandler : ICommandHandler<PlaceOrder, Guid>
{
    private readonly IOrderGateway _orders;

    public PlaceOrderHandler(IOrderGateway orders)
    {
        _orders = orders;
    }

    public async Task<Guid> HandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        var orderId = Guid.NewGuid();
        await _orders.CreateAsync(orderId, command.CustomerId, command.TotalAmount, cancellationToken).ConfigureAwait(false);
        return orderId;
    }
}

[Fact]
public async Task PlaceOrderHandler_WithPositiveTotal_CreatesOrder()
{
    var gateway = new RecordingOrderGateway();
    var handler = new PlaceOrderHandler(gateway);
    var customerId = Guid.NewGuid();

    var orderId = await handler.HandleAsync(new PlaceOrder(customerId, 42m), CancellationToken.None).ConfigureAwait(false);

    Assert.NotEqual(Guid.Empty, orderId);
    Assert.Equal(42m, gateway.CreatedTotal);
}
```

Malformed input belongs to a validator, not to handler logic, so assert rejection through the harness or a wired host in the next sections.

## Test One Message Pipeline with MediationHarness

`MediationHarness`, from `LiteBus.Testing.Mediation`, runs the shipped pipeline strategies over handler instances the test builds. It needs no host, container, or database, and it runs the real stage runner with its fixed stage order, validator aggregation, and priority ordering. Refusals are reported in the result instead of thrown, and faults propagate so a broken handler fails the test as a fault.

```csharp
public sealed class PlaceOrderValidator : ICommandValidator<PlaceOrder>
{
    public Task<Validity> ValidateAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        if (command.CustomerId == Guid.Empty)
        {
            return Task.FromResult(Validity.Invalid("CustomerId is required.", nameof(command.CustomerId)));
        }

        return Task.FromResult(Validity.Valid);
    }
}

[Fact]
public async Task PlaceOrder_WithEmptyCustomer_IsInvalidAndHandlerDoesNotRun()
{
    var handler = new PlaceOrderHandler(new RecordingOrderGateway());

    var result = await MediationHarness.For<PlaceOrder>()
        .With(new PlaceOrderValidator())
        .With(handler)
        .RunAsync(new PlaceOrder(Guid.Empty, 42m))
        .ConfigureAwait(false);

    Assert.Equal(MediationOutcome.Invalid, result.Outcome);
    Assert.True(result.IsInvalid);
    Assert.False(result.MainHandlerRan);
    Assert.Contains(PreStage.Validator, result.StagesRun);
    Assert.Single(result.Failures);
}
```

| Member | Use |
| --- | --- |
| `MediationHarness.For<TMessage>()` | Start a harness for one message type |
| `.With(handler)` | Add one handler instance, registered by concrete type |
| `.WithTags(tags)` | Run under mediation tags |
| `.RunAsync(message)` | Run a message that produces no result |
| `.RunAsync<TResult>(message)` | Run a message that produces one, and read `Value` |
| `.EvaluateAsync(message)` | Run the decision stages without performing the message |

`MediationHarnessResult` carries `Outcome`, `StagesRun`, `Reason`, `Code`, `Failures`, `Value`, and `MainHandlerRan`, plus `IsSuccess`, `IsDenied`, and `IsInvalid`. `StagesRun` records the pre stages that ran in order, and a stage with no registered handler is skipped and absent from the list. `MainHandlerRan` is separate from the outcome because that is the question a test of a guard or a validator asks. Supply handler instances directly, constructing the handler under test with its fakes, exactly as a host would resolve them apart from composition.

The harness deliberately leaves out composition. It registers instances directly, so it proves nothing about a registration a host would reject, a module graph, or a container lifetime. Assert those behaviors against a wired host.

## Record What Production Code Sends

When the code under test sends messages instead of handling them, such as a controller or an application service, replace the mediator with a recording double from `LiteBus.Testing.Mediation` and assert on what was recorded. The doubles implement the mediator interfaces without running the pipeline, their recording properties return snapshots, and `Clear` empties the recordings.

| Double | Records | Returns |
| --- | --- | --- |
| `TestCommandMediator` | `Commands` for sends, `Evaluated` for evaluations | Default results and allowed decisions |
| `TestQueryMediator` | `Queries` for queries, `Evaluated` for evaluations | The stubbed `NextResult`, consumed once per call |
| `TestEventMediator` | `Events` for both publish overloads | Nothing |

```csharp
[Fact]
public async Task PlaceOrderAsync_SendsPlaceOrderCommand()
{
    var commands = new TestCommandMediator();
    var service = new OrderService(commands);
    var orderId = Guid.NewGuid();

    await service.PlaceOrderAsync(orderId, CancellationToken.None).ConfigureAwait(false);

    Assert.Equal(1, commands.Commands.Count);
    Assert.IsType<PlaceOrder>(commands.Commands[0]);
}
```

A recording double runs no guards or validators, so `EvaluateAsync` through a double can only report that nothing objected. Assert the decision itself through `MediationHarness` or a wired host. `TestQueryMediator.NextResult` is single-use, so stub it before every query call, and a stub of the wrong type throws `InvalidCastException`.

### Give Idempotency an In-Memory Store

`InMemoryIdempotencyStore`, also from `LiteBus.Testing.Mediation`, implements `IIdempotencyStore` in process memory for tests that enable command idempotency. Register one instance as `IIdempotencyStore`, call `EnableIdempotency()` on the command builder, and declare the key on the command as described in [Command Idempotency](../policies/idempotency.md). A repeated send with the same key does not run the handler again, and `AppliedKeys` lists the keys recorded as applied. The constructor accepts a `TimeProvider` and a claim timeout, which defaults to five minutes, so a test can advance a manual clock past an unsettled claim takeover. The store forgets every key when the process restarts and shares nothing across processes, so it proves pipeline behavior in one process only.

```csharp
var clock = new ManualTimeProvider(new DateTimeOffset(2026, 6, 6, 8, 0, 0, TimeSpan.Zero));
var store = new InMemoryIdempotencyStore(clock, TimeSpan.FromMinutes(5));

var services = new ServiceCollection();
services.AddSingleton<IIdempotencyStore>(store);
services.AddLiteBus(builder =>
{
    builder.AddMessaging(messaging => { });
    builder.AddCommands(commands =>
    {
        commands.Register<PlaceOrderHandler>();
        commands.EnableIdempotency();
    });
});
```

## Test a Wired Host

Build a real provider with `AddLiteBus` and send through `ICommandMediator`, `IQueryMediator`, or `IEventMediator` to prove registration, lifetimes, and stage composition together. Assert on repository or store state after the send, not on registration presence alone.

```csharp
[Fact]
public async Task SendAsync_PlaceOrder_CreatesOrderInRepository()
{
    await using var provider = BuildProvider();
    var mediator = provider.GetRequiredService<ICommandMediator>();
    var repository = provider.GetRequiredService<IOrderRepository>();
    var customerId = Guid.NewGuid();

    var orderId = await mediator.SendAsync(new PlaceOrder(customerId, 42m), null, CancellationToken.None).ConfigureAwait(false);

    var stored = await repository.FindAsync(orderId, CancellationToken.None).ConfigureAwait(false);
    Assert.NotNull(stored);
    Assert.Equal(42m, stored.TotalAmount);
}
```

Open generic handlers participate in a wired host the same way as concrete handlers: register the open generic type next to the concrete handlers and assert that it ran for each message. A test that builds a `MessageRegistry` by hand uses a new registry instance per test case, for the reasons in [Isolate Every Test](#isolate-every-test).

### Validate Composition Without Starting a Host

Some composition mistakes surface only when a host starts, such as a singleton that captures a scoped service or a missing registration resolved by a hosted service. `LiteBusHostValidation.Validate`, from `LiteBus.Testing.Hosting`, finds them in a unit test with no database, broker, or running host. It builds the provider with scope and build validation, resolves every manifest startup task, background service, and diagnostic check plus every `IHostedService` from the root provider, and starts nothing. Every failure is collected and reported through `LiteBusHostValidationException.Failures`. The same call runs the composition checks `AddLiteBus` performs and, for durable compositions, a contract serialize-and-read round trip for every registered contract and an event-consistency check that every staged event type has a handler or a declared decision. `LiteBusHostValidationOptions` switches the round-trip and event-consistency checks off individually and reports a contract the sample factory cannot build as skipped instead of failed when `FailOnMissingSample` is `false`.

```csharp
[Fact]
public void HostComposition_ContainerIsValid()
{
    var services = new ServiceCollection();
    ConfigureTestHost(services);

    LiteBusHostValidation.Validate(services);
}
```

Run one such test per host composition, built for the test alone. Do not call the method on a service collection the host builds afterwards, because validation builds and disposes its own provider and a disposed provider can break the host build that follows. An application with no test project can validate the provider it already built with `ValidateLiteBusHost()` from `LiteBus.Runtime.Extensions.Microsoft.Hosting`, for example behind a `--validate-composition` command-line switch that a CI step runs after building the host and before running it.

### Test an HTTP Host with WebApplicationFactory

Each `AddLiteBus` call builds a fresh `IMessageRegistry` for that composition, so a new `WebApplicationFactory` instance carries its own handler registrations and never shares them with another factory in the same process. Register LiteBus modules inside `ConfigureTestServices` for each factory, replace the application database registration with a test database, and create the schema before the factory serves requests.

```csharp
public sealed class AppWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection;

    public AppWebApplicationFactory()
    {
        _connection = new SqliteConnection("Filename=:memory:");
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.ConfigureTestServices(ConfigureServices);
    }

    private void ConfigureServices(IServiceCollection services)
    {
        services.RemoveAll<DbContextOptions<AppDbContext>>();
        services.AddDbContextPool<AppDbContext>(ConfigureSqlite);
        services.AddLiteBus(ConfigureLiteBus);
    }

    private void ConfigureSqlite(DbContextOptionsBuilder options)
    {
        options.UseSqlite(_connection);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _connection.Dispose();
        }

        base.Dispose(disposing);
    }
}
```

## Test Durable Inbox and Outbox Delivery

Inbox and outbox tests follow one pattern: register the axis module, in-memory storage, and a dispatcher, then accept or enqueue and drive the processor explicitly. The in-memory storage packages implement every store role on one thread-safe instance and honor `TimeProvider` for lease expiry and retry visibility, so a manual clock replaces real-time waits. Use the in-process dispatcher to run the real event or command pipeline, and mock a mediator only when testing code outside the dispatch packages.

### Drive One Processor Pass or a Drain

`ProcessorPassHelpers`, from `LiteBus.Testing.DurableMessaging`, resolves the processor from the provider and runs one pass, or drains passes until a pass leases nothing. Rows hidden behind a retry visibility timestamp stay pending until the clock reaches them, so advance the manual clock and drain again.

```csharp
public sealed record ChargePayment(Guid OrderId, decimal Amount) : ICommand;

public sealed record OrderSubmitted(Guid OrderId);

private static void ConfigureInbox(InboxModuleBuilder inbox)
{
    inbox.Contracts.Register<ChargePayment>("payments.charge-payment", 1);
    inbox.UseInMemoryStorage();
    inbox.UseInProcessDispatch();
}

[Fact]
public async Task AcceptAsync_ChargePayment_ProcessPendingRunsHandler()
{
    await using var provider = BuildProvider();
    var inbox = provider.GetRequiredService<IInbox>();

    var receipt = await inbox.AcceptAsync(new ChargePayment(orderId, 42m), CancellationToken.None).ConfigureAwait(false);
    var pass = await ProcessorPassHelpers.RunInboxPassAsync(provider, CancellationToken.None).ConfigureAwait(false);

    Assert.Equal(1, pass.SucceededCount);
}

[Fact]
public async Task EnqueueAsync_OrderSubmitted_DrainPublishesEvent()
{
    await using var provider = BuildProvider();
    var outbox = provider.GetRequiredService<IOutbox>();

    var receipt = await outbox.EnqueueAsync(new OrderSubmitted(orderId), CancellationToken.None).ConfigureAwait(false);
    var drain = await ProcessorPassHelpers.DrainOutboxAsync(provider).ConfigureAwait(false);

    Assert.Equal(1, drain.SucceededCount);
}
```

### Use the Shared In-Memory Test Host and Store Doubles

`InboxOutboxTestHost.Create`, from `LiteBus.Testing.DurableMessaging`, builds an isolated provider with in-memory inbox and outbox storage and an optional `TimeProvider`. The host registers no message contracts and no dispatcher, so register the contract on the resolved `IMessageContractRegistry` and add a dispatcher through the service configuration callback before accepting or enqueueing. `GetInbox()` and `GetOutbox()` resolve the writers from the host provider.

`TestInboxStore` and `TestOutboxStore` bind every store role to one process-local instance, and `AddInboxStoreRoles` or `AddOutboxStoreRoles` registers all roles for a shared instance you construct. Each store exposes `Get(messageId)` for direct envelope assertions. `AddTestTransactionalOutbox` and `AddTestTransactionalInbox` additionally bind an in-memory transactional writer, and they must run after `AddLiteBus` so the test roles win over module registrations. The in-memory transactional writers write immediately because there is no transaction to enlist in, so they prove accept, enqueue, and processor behavior, not rollback.

```csharp
var clock = new ManualTimeProvider(new DateTimeOffset(2026, 6, 6, 8, 0, 0, TimeSpan.Zero));
var store = new TestOutboxStore(timeProvider: clock);

var services = new ServiceCollection();
services.AddLiteBus(ConfigureLiteBus);
services.AddTestTransactionalOutbox(store);
var provider = services.BuildServiceProvider();

using var scope = provider.CreateScope();
var outbox = scope.ServiceProvider.GetRequiredService<ITransactionalOutbox>();
var receipt = await outbox.EnqueueAsync(new OrderSubmitted(orderId)).ConfigureAwait(false);
await ProcessorPassHelpers.DrainOutboxAsync(provider).ConfigureAwait(false);

Assert.Equal(OutboxStatus.Published, store.Get(receipt.Id).Status);
```

`ScriptedOutboxDispatcher`, from the same package, fails scripted contract names while other dispatches proceed normally or delegate to an inner dispatcher. `FailNext` fails the next N dispatches of one contract, `FailAlways` fails every dispatch until cleared, `GetAttemptCount` reports attempts per contract, and `AttemptedEnvelopes` and `DispatchedEnvelopes` record what the processor tried. Register it through an `IOutboxDispatcherModule` that registers the instance, as shown in [Extending LiteBus](../extending/README.md), and assert retry and dead-letter transitions against the store or the harness reads in the next section.

### Read and Deliver the Outbox with OutboxTestHarness

`OutboxTestHarness`, from `LiteBus.Testing.DurableMessaging`, reads and delivers the outbox of one composed test host. Typed reads deserialize payloads with the host `IMessageSerializer`, so a test asserts the exact staged event without raw store queries. `OutboxTestEnvelope<TEvent>` pairs each deserialized `Message` payload with its stored `Envelope` row, including status, attempt count, last error, and contract fields. Delivery requires an outbox query role in the provider, and reads require the serializer, so register the outbox module and a store in the host under test.

| Helper | Use |
| --- | --- |
| `ReadStagedAsync<TEvent>(status, tenantId, handler)` | Read staged envelopes with typed payloads |
| `ReadDeadLettersAsync<TEvent>()` | Read dead letters with attempt and error fields |
| `ReadEnvelopesAsync(filter)` | Read stored envelope rows matching a filter |
| `DeliverOneHopAsync(ignoreVisibilityDelay, maxVisibilityAhead)` | Deliver only the rows captured at call start |
| `DrainAllAsync(ignoreVisibilityDelay, maxPasses)` | Deliver pass by pass until no captured work remains |
| `RedeliverAsync(messageId)` | Replay one published envelope through the dispatcher |

```csharp
[Fact]
public async Task OrderSubmitted_StagedThenDeliveredInOneHop()
{
    var harness = OutboxTestHarness.Create(provider);

    var staged = await harness.ReadStagedAsync<OrderSubmitted>().ConfigureAwait(false);
    Assert.Single(staged);
    Assert.Equal(orderId, staged[0].Message.OrderId);

    var hop = await harness.DeliverOneHopAsync().ConfigureAwait(false);
    Assert.Equal(1, hop.SucceededCount);

    var published = await harness.ReadEnvelopesAsync(new OutboxMessageFilter { Statuses = [OutboxStatus.Published] }).ConfigureAwait(false);
    await harness.RedeliverAsync(published[0].Id).ConfigureAwait(false);
}
```

`DeliverOneHopAsync` captures the pending and failed envelope identifiers that exist when the call starts and delivers only those rows, so follow-on envelopes staged by reactions during delivery stay pending for the next call and one-hop reaction assertions stay deterministic. `DrainAllAsync` recaptures visible envelopes on every pass until no captured work remains, including the final idle pass, and throws when the pass budget runs out. Both calls accept `ignoreVisibilityDelay` and `maxVisibilityAhead` to flush envelopes persisted with an immediate-dispatch fallback delay without polling sleeps, and every delivery call first waits for tracked background immediate dispatches when the host registered an `IOutboxImmediateDispatchMonitor`. `RedeliverAsync` replays one already published envelope through the registered dispatcher with its stored bytes and persists nothing, which proves at-least-once handling through the real dispatcher and subscribers. It throws `InvalidOperationException` when no envelope exists for the identifier or the envelope is not in the `Published` state.

### Wake Sagas Deterministically

`SagaTestHelpers`, also from `LiteBus.Testing.DurableMessaging`, wakes sagas in a composed host with background processors disabled. Scheduled wakeups are outbox envelopes with a visibility timestamp, so `RunDueSagaWakeupsAsync` delivers the wakeup envelopes due at the provider clock time and leaves future wakeups pending. `ResumeSagaAsync` enqueues one wakeup for a saga definition and correlation key, with an optional tenant, and delivers it unless immediate dispatch already published it. A wakeup that dead-letters or cannot be claimed throws instead of reporting a resume that did not happen.

```csharp
var wakeups = await SagaTestHelpers.RunDueSagaWakeupsAsync(provider).ConfigureAwait(false);
Assert.Equal(1, wakeups.SucceededCount);

await SagaTestHelpers.ResumeSagaAsync(provider, "order-fulfillment", orderId.ToString(), cancellationToken: CancellationToken.None).ConfigureAwait(false);
```

Saga definitions, correlations, and wakeup behavior are covered in [Sagas](../durable-messaging/sagas.md).

## Control Background Services, Clocks, and Audit Linking

### Disable LiteBus Background Services

`DisableLiteBusBackgroundServices`, from `LiteBus.Testing.Hosting`, removes the LiteBus hosted service registrations from a service collection after `AddLiteBus` and before the provider or host builds. Hosted services your application registered itself stay registered, and only LiteBus registrations are removed, including the single orchestrator registration that runs manifest startup tasks and background services. Drive processor passes explicitly with the helpers in the previous section instead of racing background loops. In a `WebApplicationFactory` test, call the method from the factory service configuration callback.

```csharp
var services = new ServiceCollection();
services.AddLiteBus(ConfigureLiteBus);
services.DisableLiteBusBackgroundServices();
var provider = services.BuildServiceProvider();
```

### Wait for a Running Outbox to Settle

When background processors stay enabled, `LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync` waits until no background immediate dispatch is in flight and no pending, publishing, or failed envelope blocks the outbox. Messages whose visibility time is still in the future count as idle unless `ignoreFutureVisible` is `false`. The wait throws `TimeoutException` when the timeout elapses with blocking messages remaining, so an HTTP contract test settles on observed state instead of a fixed delay.

```csharp
await LiteBusHostedServiceExtensions.WaitForOutboxIdleAsync(provider, TimeSpan.FromSeconds(30)).ConfigureAwait(false);
```

### Advance a Fake Clock

`ManualTimeProvider`, from `LiteBus.Testing`, is a thread-safe `TimeProvider` whose UTC time moves only when the test calls `Advance` or `SetUtcNow`. Register one clock instance as `TimeProvider` for the test host, or pass it through `UseTimeProvider` on the messaging and storage builders, and thread the same instance through every axis that leases, retries, or expires work. `InboxOutboxTestHost.Create` applies its `timeProvider` argument to messaging and to both in-memory storage registrations. Relational stores honor an explicit non-system `TimeProvider` for visibility, expiry, and renewal, so the same advance-and-drive pattern works without real-time waits.

```csharp
var clock = new ManualTimeProvider(new DateTimeOffset(2026, 6, 6, 8, 0, 0, TimeSpan.Zero));

var services = new ServiceCollection();
services.AddSingleton<TimeProvider>(clock);
services.AddLiteBus(ConfigureLiteBus);
var provider = services.BuildServiceProvider();

// After a lease is taken or a pass fails with a retry delay:
clock.Advance(TimeSpan.FromMinutes(2));
await ProcessorPassHelpers.DrainOutboxAsync(provider).ConfigureAwait(false);
```

### Link Pending Audit Records on Demand

When auditing runs in a composed test host with the sweep background service disabled, resolve the public `IAuditLinker` from `LiteBus.Auditing.Abstractions` and link pending records explicitly. `SweepAsync(TimeSpan.Zero)` links every pending staged record across segments at once and returns the count linked, while `LinkPendingAsync(segment)` links one segment in commit order. Auditing setup and modes are covered in [Auditing](../policies/auditing.md).

```csharp
var linker = provider.GetRequiredService<IAuditLinker>();

var linked = await linker.SweepAsync(TimeSpan.Zero).ConfigureAwait(false);
Assert.Equal(1, linked);
```

## Test Projections

`ProjectionAssertions`, from `LiteBus.Testing.Projections`, proves projection contracts against the in-memory runner over a fresh in-memory projection store, so an assertion covers the effective read-model rows and not a model of them. Stateless and stateful projections share the same helpers with semantics matched to each contract. Use record read models for value equality, rows are ordered by key text before comparison, and a failed assertion throws `ProjectionAssertionException` naming the projection and the differing row.

| Helper | Proves |
| --- | --- |
| `AssertIdempotent(projection, message)` | Repeating or redelivering one event leaves the same rows |
| `AssertOutOfOrderSafe(projection, newer, older)` | Retrying an older event after a newer one does not regress rows |
| `AssertLiveMatchesRebuilt(projection, events)` | Live application and a full rebuild converge on the same rows |

```csharp
public sealed record OrderSummaryRow(Guid OrderId, decimal TotalAmount, string Status);

public sealed class OrderSubmittedProjection : IProjection<OrderSummaryRow, Guid, OrderSubmitted>
{
    public IReadOnlyList<ProjectionWrite<OrderSummaryRow, Guid>> Project(OrderSubmitted message)
    {
        var row = new OrderSummaryRow(message.OrderId, 0m, "Submitted");
        return [new ProjectionWrite<OrderSummaryRow, Guid>.Upsert(message.OrderId, row)];
    }
}

[Fact]
public async Task OrderSubmittedProjection_RepeatingEventLeavesSameRows()
{
    var projection = new OrderSubmittedProjection();
    var message = new OrderSubmitted(orderId);

    await ProjectionAssertions.AssertIdempotent(projection, message, "order-summary").ConfigureAwait(false);
    await ProjectionAssertions.AssertLiveMatchesRebuilt(projection, [message], "order-summary").ConfigureAwait(false);
}
```

For a stateless projection, `AssertOutOfOrderSafe` compares older-then-newer against newer-then-older, so rows need a version-guarded write such as `UpsertIfNewer` to converge in both orders. For a stateful projection, the same helper compares newer alone against newer followed by the older retry, so a versioned read model that skips stale retries passes by construction. Projection contracts, writes, and storage are covered in [Projections](../policies/projections.md).

## Test Transports and Custom Adapters

### Script Publish Failures with TestMessageTransport

`TestMessageTransport`, from `LiteBus.Testing.Transport`, implements `ITransportPublisher` only and records every successful publication in `Published`. Set `NextPublishException` to fail the next publish exactly once, which concurrent publishes observe as one scripted failure, or set `IsDisconnected` to fail every publish with `InvalidOperationException`. `Clear` empties the recordings and resets the failure state. The double has no consume loop and no acknowledgement semantics, so ingress behavior tests run against the in-memory transport or a broker fixture instead.

```csharp
[Fact]
public async Task PublishAsync_WithScriptedFailure_ThrowsAndRecordsNothing()
{
    var transport = new TestMessageTransport
    {
        NextPublishException = new TimeoutException("broker unreachable")
    };
    var request = new TransportPublishRequest
    {
        Destination = "orders.outbox",
        Body = JsonSerializer.SerializeToUtf8Bytes(new OrderSubmitted(orderId))
    };

    async Task PublishOnceAsync()
    {
        await transport.PublishAsync(request, CancellationToken.None).ConfigureAwait(false);
    }

    var failure = await Assert.ThrowsAsync<TimeoutException>(PublishOnceAsync).ConfigureAwait(false);

    Assert.Equal("broker unreachable", failure.Message);
    Assert.Empty(transport.Published);
}
```

### Prove a Custom Store or Transport

Adapter authors prove a store by inheriting `InboxStoreContractTests` or `OutboxStoreContractTests` from `LiteBus.Storage.Testing` and returning fresh store roles for every test through `CreateStore`. Override `UsesDatabaseClock` when the store honors caller timestamps instead of a database clock, so lease expiry tests advance a timestamp instead of waiting in real time. Adapter authors prove a transport by inheriting `TransportContractTests` from `LiteBus.Transport.Testing` and returning an isolated `TransportContractContext` for every scenario. The inherited suite verifies payload and header round trips, explicit redelivery, and pre-publication cancellation. Registration recipes and context construction are covered in [Extending LiteBus](../extending/README.md).

## Test Packages at a Glance

| Package | Members |
| --- | --- |
| `LiteBus.Testing` | `ManualTimeProvider`, `LiteBusTestBase` |
| `LiteBus.Testing.Mediation` | `MediationHarness`, `TestCommandMediator`, `TestQueryMediator`, `TestEventMediator`, `InMemoryIdempotencyStore` |
| `LiteBus.Testing.DurableMessaging` | `ProcessorPassHelpers`, `OutboxTestHarness`, `SagaTestHelpers`, `InboxOutboxTestHost`, `TestInboxStore`, `TestOutboxStore`, `ScriptedOutboxDispatcher` |
| `LiteBus.Testing.Hosting` | `DisableLiteBusBackgroundServices`, `WaitForOutboxIdleAsync`, `LiteBusHostValidation` |
| `LiteBus.Testing.Transport` | `TestMessageTransport` |
| `LiteBus.Testing.Projections` | `ProjectionAssertions` |
| `LiteBus.Storage.Testing` | `InboxStoreContractTests`, `OutboxStoreContractTests` |
| `LiteBus.Transport.Testing` | `TransportContractTests`, `TransportContractContext` |

If you contribute to the LiteBus repository, follow the executor inventory, fixtures, environment variables, and scenario matrices in `docs/maintainers/integration-tests.md` on GitHub.

## Next

- [Extending LiteBus](../extending/README.md): prove custom modules, stores, dispatchers, and transports with the shared contract suites.
- [Projections](../policies/projections.md): read-model contracts behind the projection assertions on this page.
- [Durable Messaging Walkthrough](../durable-messaging/walkthrough.md): inbox, outbox, and saga delivery behavior driven by these helpers.
