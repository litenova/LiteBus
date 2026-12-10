using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Mediator.UnitTests.Projections;

public sealed class ProjectionEventHandlerTests
{
    [Fact]
    public async Task HandleAsync_WithSelectorOverride_ShouldRunWithSelectorIdentity()
    {
        var runner = new RecordingRunner();
        var projection = new HandlerCustomerProjection();
        var registry = RegistryFor(projection, "customers", selector: message => ((CustomerRenamed) message).CustomerId);
        var envelopeId = Guid.NewGuid();
        var context = ContextWithEnvelope(envelopeId);
        var handler = new StatelessProjectionHandler<CustomerRow, string, CustomerRenamed>(
            projection,
            runner,
            context,
            registry);

        await handler.HandleAsync(new CustomerRenamed("c1", "North", 1)).ConfigureAwait(false);

        runner.StatelessCalls.Should().ContainSingle();
        var call = runner.StatelessCalls[0];
        call.ProjectionName.Should().Be("customers");
        call.EventId.Should().Be("c1");
        call.Writes.Should().ContainSingle()
            .Which.Should().Be(new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("North", 1)));
    }

    [Fact]
    public async Task HandleAsync_WithoutSelector_ShouldReadEnvelopeIdFromExecutionContext()
    {
        var runner = new RecordingRunner();
        var projection = new HandlerCustomerProjection();
        var registry = RegistryFor(projection, "customers");
        var envelopeId = Guid.NewGuid();
        var handler = new StatelessProjectionHandler<CustomerRow, string, CustomerRenamed>(
            projection,
            runner,
            ContextWithEnvelope(envelopeId),
            registry);

        await handler.HandleAsync(new CustomerRenamed("c1", "North", 1)).ConfigureAwait(false);

        runner.StatelessCalls.Should().ContainSingle().Which.EventId.Should().Be(envelopeId.ToString("D"));
    }

    [Fact]
    public async Task HandleAsync_WithoutDispatchContext_ShouldFallBackToCausationId()
    {
        var runner = new RecordingRunner();
        var projection = new HandlerCustomerProjection();
        var registry = RegistryFor(projection, "customers");
        var context = new FakeExecutionContext(
            cause: new MediationCause("workflow-1", "message-9", MediationCauseSource.DomainEvent));
        var handler = new StatelessProjectionHandler<CustomerRow, string, CustomerRenamed>(
            projection,
            runner,
            context,
            registry);

        await handler.HandleAsync(new CustomerRenamed("c1", "North", 1)).ConfigureAwait(false);

        runner.StatelessCalls.Should().ContainSingle().Which.EventId.Should().Be("message-9");
    }

    [Fact]
    public async Task HandleAsync_WithoutCausationId_ShouldThrowInsteadOfUsingCorrelationId()
    {
        var runner = new RecordingRunner();
        var projection = new HandlerCustomerProjection();
        var registry = RegistryFor(projection, "customers");
        var context = new FakeExecutionContext(
            cause: new MediationCause("workflow-1", "  ", MediationCauseSource.DomainEvent));
        var handler = new StatelessProjectionHandler<CustomerRow, string, CustomerRenamed>(
            projection,
            runner,
            context,
            registry);

        var act = () => handler.HandleAsync(new CustomerRenamed("c1", "North", 1));

        await act.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("*event identifier selector*").ConfigureAwait(false);
        runner.StatelessCalls.Should().BeEmpty();
    }

    [Fact]
    public async Task HandleAsync_WithoutDurableIdentity_ShouldThrow()
    {
        var handler = new StatelessProjectionHandler<CustomerRow, string, CustomerRenamed>(
            new HandlerCustomerProjection(),
            new RecordingRunner(),
            new FakeExecutionContext(),
            RegistryFor(new HandlerCustomerProjection(), "customers"));

        var act = () => handler.HandleAsync(new CustomerRenamed("c1", "North", 1));

        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
    }

    [Fact]
    public async Task HandleAsync_WithStatefulProjection_ShouldRunWithContextIdentity()
    {
        var runner = new RecordingRunner();
        var projection = new HandlerOrderCountProjection();
        var message = new OrderPlaced("o1", 2);
        var envelopeId = Guid.NewGuid();
        var registry = new ProjectionRegistry().Register(new ProjectionDescriptor(
            "orders",
            typeof(CounterRow),
            typeof(string),
            typeof(OrderPlaced),
            typeof(HandlerOrderCountProjection),
            isStateful: true,
            "orders",
            dispatchImmediately: false,
            eventIdSelector: null));
        var handler = new StatefulProjectionHandler<CounterRow, string, OrderPlaced>(
            projection,
            runner,
            ContextWithEnvelope(envelopeId),
            registry);

        await handler.HandleAsync(message).ConfigureAwait(false);

        runner.StatefulCalls.Should().ContainSingle();
        var call = runner.StatefulCalls[0];
        call.ProjectionName.Should().Be("orders");
        call.EventId.Should().Be(envelopeId.ToString("D"));
        call.Projection.Should().BeSameAs(projection);
        call.Message.Should().BeSameAs(message);
    }

    [Fact]
    public async Task HandleAsync_WithPlainDomainEvent_ShouldRunStatefulProjection()
    {
        // A domain event from a model that takes no dependency on LiteBus is a plain record, exactly as an event handler accepts it.
        var runner = new RecordingRunner();
        var projection = new ShippedOrderProjection();
        var message = new OrderShipped("o1");
        var envelopeId = Guid.NewGuid();
        var registry = new ProjectionRegistry().Register(new ProjectionDescriptor(
            "shipped-orders",
            typeof(CounterRow),
            typeof(string),
            typeof(OrderShipped),
            typeof(ShippedOrderProjection),
            isStateful: true,
            "shipped-orders",
            dispatchImmediately: false,
            eventIdSelector: null));
        var handler = new StatefulProjectionHandler<CounterRow, string, OrderShipped>(
            projection,
            runner,
            ContextWithEnvelope(envelopeId),
            registry);

        await handler.HandleAsync(message).ConfigureAwait(false);

        runner.StatefulCalls.Should().ContainSingle();
        runner.StatefulCalls[0].EventId.Should().Be(envelopeId.ToString("D"));
        runner.StatefulCalls[0].Message.Should().BeSameAs(message);
    }

    [Fact]
    public async Task Handler_WithUnregisteredProjection_ShouldThrow()
    {
        var act = () => new StatelessProjectionHandler<CustomerRow, string, CustomerRenamed>(
            new HandlerCustomerProjection(),
            new RecordingRunner(),
            new FakeExecutionContext(),
            new ProjectionRegistry());

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public async Task HandleAsync_WithBlankSelectorIdentity_ShouldThrow()
    {
        var projection = new HandlerCustomerProjection();
        var registry = RegistryFor(projection, "customers", selector: _ => "  ");
        var handler = new StatelessProjectionHandler<CustomerRow, string, CustomerRenamed>(
            projection,
            new RecordingRunner(),
            ContextWithEnvelope(Guid.NewGuid()),
            registry);

        var act = () => handler.HandleAsync(new CustomerRenamed("c1", "North", 1));

        await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
    }

    [Fact]
    public async Task HandleAsync_WithNullMessage_ShouldThrow()
    {
        var projection = new HandlerOrderCountProjection();
        var registry = new ProjectionRegistry().Register(new ProjectionDescriptor(
            "orders",
            typeof(CounterRow),
            typeof(string),
            typeof(OrderPlaced),
            typeof(HandlerOrderCountProjection),
            isStateful: true,
            "orders",
            dispatchImmediately: false,
            eventIdSelector: null));
        var handler = new StatefulProjectionHandler<CounterRow, string, OrderPlaced>(
            projection,
            new RecordingRunner(),
            ContextWithEnvelope(Guid.NewGuid()),
            registry);

        var act = () => handler.HandleAsync(null!);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    private static ProjectionRegistry RegistryFor(
        HandlerCustomerProjection projection,
        string projectionName,
        Func<object, string>? selector = null)
    {
        return new ProjectionRegistry().Register(new ProjectionDescriptor(
            projectionName,
            typeof(CustomerRow),
            typeof(string),
            typeof(CustomerRenamed),
            projection.GetType(),
            isStateful: false,
            projectionName,
            dispatchImmediately: false,
            selector));
    }

    private static FakeExecutionContext ContextWithEnvelope(Guid envelopeId)
    {
        var cause = new MediationCause(envelopeId.ToString("D"), envelopeId.ToString("D"), MediationCauseSource.Outbox);
        var dispatch = new OutboxDispatchContext(
            envelopeId,
            "test.contract",
            1,
            cause,
            ExecutionIdentity.Anonymous,
            OutboxDispatchKind.Background);

        return new FakeExecutionContext(
            new Dictionary<string, object> { [OutboxDispatchContext.MediationItemsKey] = dispatch },
            cause);
    }

    private sealed record CustomerRow(string Name, long SourceVersion);

    private sealed record CounterRow(int Count);

    private sealed record CustomerRenamed(string CustomerId, string Name, long Version) : IEvent;

    private sealed record OrderPlaced(string OrderId, int Quantity) : IEvent;

    private sealed class HandlerCustomerProjection : IProjection<CustomerRow, string, CustomerRenamed>
    {
        public IReadOnlyList<ProjectionWrite<CustomerRow, string>> Project(CustomerRenamed message)
        {
            return [new ProjectionWrite<CustomerRow, string>.Upsert(message.CustomerId, new CustomerRow(message.Name, message.Version))];
        }
    }

    private sealed record OrderShipped(string OrderId);

    private sealed class ShippedOrderProjection : IStatefulProjection<CounterRow, string, OrderShipped>
    {
        public IReadOnlyList<string> KeysFor(OrderShipped message)
        {
            return [message.OrderId];
        }

        public CounterRow? Apply(string key, CounterRow? current, OrderShipped message)
        {
            return new CounterRow((current?.Count ?? 0) + 1);
        }
    }

    private sealed class HandlerOrderCountProjection : IStatefulProjection<CounterRow, string, OrderPlaced>
    {
        public IReadOnlyList<string> KeysFor(OrderPlaced message)
        {
            return [message.OrderId];
        }

        public CounterRow? Apply(string key, CounterRow? current, OrderPlaced message)
        {
            return new CounterRow((current?.Count ?? 0) + message.Quantity);
        }
    }

    private sealed class FakeExecutionContext : IExecutionContext
    {
        public FakeExecutionContext(IDictionary<string, object>? items = null, MediationCause? cause = null)
        {
            Items = items ?? new Dictionary<string, object>();
            Cause = cause;
        }

        public CancellationToken CancellationToken => CancellationToken.None;

        public DateTimeOffset HandledAt => DateTimeOffset.UnixEpoch;

        public IDictionary<string, object> Items { get; }

        public IHandleContextData Data { get; } = new HandleContextData();

        public IReadOnlyCollection<string> Tags { get; } = [];

        public object? MessageResult { get; set; }

        public bool PostHandlersSuppressed => false;

        public MediationCause? Cause { get; }

        public void SuppressPostHandlers()
        {
        }
    }

    private sealed class RecordingRunner : IProjectionTransactionRunner
    {
        public List<StatelessCall> StatelessCalls { get; } = [];

        public List<StatefulCall> StatefulCalls { get; } = [];

        public Task RunStatelessAsync<TReadModel, TKey, TEvent>(
            string projectionName,
            string eventId,
            IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes,
            CancellationToken cancellationToken = default)
            where TReadModel : class
            where TKey : notnull
            where TEvent : notnull
        {
            StatelessCalls.Add(new StatelessCall(projectionName, eventId, writes.Cast<object>().ToArray()));
            return Task.CompletedTask;
        }

        public Task RunStatefulAsync<TReadModel, TKey, TEvent>(
            string projectionName,
            string eventId,
            IStatefulProjection<TReadModel, TKey, TEvent> projection,
            TEvent message,
            CancellationToken cancellationToken = default)
            where TReadModel : class
            where TKey : notnull
            where TEvent : notnull
        {
            StatefulCalls.Add(new StatefulCall(projectionName, eventId, projection, message!));
            return Task.CompletedTask;
        }
    }

    private sealed record StatelessCall(string ProjectionName, string EventId, IReadOnlyList<object> Writes);

    private sealed record StatefulCall(string ProjectionName, string EventId, object Projection, object Message);
}
