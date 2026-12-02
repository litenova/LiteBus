using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Mediator.UnitTests.Projections;

public sealed class ProjectionEventHandlerTests
{
    [Fact]
    public async Task HandleAsync_WithStatelessProjection_ShouldRunWritesWithEventIdentity()
    {
        var runner = new RecordingRunner();
        var projection = new CustomerProjection();
        var handler = new StatelessProjectionHandler<CustomerRow, string, CustomerRenamed>(
            projection,
            runner,
            "customers",
            message => message.CustomerId);

        await handler.HandleAsync(new CustomerRenamed("c1", "North", 1)).ConfigureAwait(false);

        runner.StatelessCalls.Should().ContainSingle();
        var call = runner.StatelessCalls[0];
        call.ProjectionName.Should().Be("customers");
        call.EventId.Should().Be("c1");
        call.Writes.Should().ContainSingle()
            .Which.Should().Be(new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("North", 1)));
    }

    [Fact]
    public async Task HandleAsync_WithStatefulProjection_ShouldRunWithEventIdentity()
    {
        var runner = new RecordingRunner();
        var projection = new OrderCountProjection();
        var message = new OrderPlaced("o1", 2);
        var handler = new StatefulProjectionHandler<CounterRow, string, OrderPlaced>(
            projection,
            runner,
            "orders",
            @event => @event.OrderId);

        await handler.HandleAsync(message).ConfigureAwait(false);

        runner.StatefulCalls.Should().ContainSingle();
        var call = runner.StatefulCalls[0];
        call.ProjectionName.Should().Be("orders");
        call.EventId.Should().Be("o1");
        call.Projection.Should().BeSameAs(projection);
        call.Message.Should().BeSameAs(message);
    }

    [Fact]
    public async Task HandleAsync_WithBlankEventIdentity_ShouldThrow()
    {
        var handler = new StatelessProjectionHandler<CustomerRow, string, CustomerRenamed>(
            new CustomerProjection(),
            new RecordingRunner(),
            "customers",
            _ => "  ");

        var act = () => handler.HandleAsync(new CustomerRenamed("c1", "North", 1));

        await act.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
    }

    [Fact]
    public async Task HandleAsync_WithNullMessage_ShouldThrow()
    {
        var handler = new StatefulProjectionHandler<CounterRow, string, OrderPlaced>(
            new OrderCountProjection(),
            new RecordingRunner(),
            "orders",
            @event => @event.OrderId);

        var act = () => handler.HandleAsync(null!);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    private sealed record CustomerRow(string Name, long SourceVersion);

    private sealed record CounterRow(int Count);

    private sealed record CustomerRenamed(string CustomerId, string Name, long Version) : IEvent;

    private sealed record OrderPlaced(string OrderId, int Quantity) : IEvent;

    private sealed class CustomerProjection : IProjection<CustomerRow, string, CustomerRenamed>
    {
        public IReadOnlyList<ProjectionWrite<CustomerRow, string>> Project(CustomerRenamed message)
        {
            return [new ProjectionWrite<CustomerRow, string>.Upsert(message.CustomerId, new CustomerRow(message.Name, message.Version))];
        }
    }

    private sealed class OrderCountProjection : IStatefulProjection<CounterRow, string, OrderPlaced>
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
            where TEvent : IEvent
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
            where TEvent : IEvent
        {
            StatefulCalls.Add(new StatefulCall(projectionName, eventId, projection, message!));
            return Task.CompletedTask;
        }
    }

    private sealed record StatelessCall(string ProjectionName, string EventId, IReadOnlyList<object> Writes);

    private sealed record StatefulCall(string ProjectionName, string EventId, object Projection, object Message);
}
