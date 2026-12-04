using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Testing.Projections;

namespace LiteBus.Mediator.UnitTests.Projections;

public sealed class ProjectionAssertionsTests
{
    [Fact]
    public async Task AssertIdempotent_WithPureStatelessProjection_ShouldPass()
    {
        await ProjectionAssertions.AssertIdempotent<CustomerRow, string, CustomerRenamed>(
            new AssertionCustomerProjection(),
            new CustomerRenamed("c1", "North", 1)).ConfigureAwait(false);
    }

    [Fact]
    public async Task AssertIdempotent_WithImpureStatelessProjection_ShouldFail()
    {
        var act = () => ProjectionAssertions.AssertIdempotent<ImpureCustomerRow, string, CustomerRenamed>(
            new ImpureCustomerProjection(),
            new CustomerRenamed("c1", "North", 1));

        await act.Should().ThrowAsync<ProjectionAssertionException>().ConfigureAwait(false);
    }

    [Fact]
    public async Task AssertIdempotent_WithStatefulProjection_ShouldPassOnRedelivery()
    {
        await ProjectionAssertions.AssertIdempotent<CounterRow, string, OrderPlaced>(
            new AssertionOrderCountProjection(),
            new OrderPlaced("o1", 2)).ConfigureAwait(false);
    }

    [Fact]
    public async Task AssertOutOfOrderSafe_WithVersionGuardedProjection_ShouldPass()
    {
        await ProjectionAssertions.AssertOutOfOrderSafe<VersionedCustomerRow, string, CustomerRenamed>(
            new AssertionVersionedCustomerProjection(),
            new CustomerRenamed("c1", "New", 2),
            new CustomerRenamed("c1", "Old", 1)).ConfigureAwait(false);
    }

    [Fact]
    public async Task AssertOutOfOrderSafe_WithUnconditionalProjection_ShouldFail()
    {
        var act = () => ProjectionAssertions.AssertOutOfOrderSafe<CustomerRow, string, CustomerRenamed>(
            new AssertionCustomerProjection(),
            new CustomerRenamed("c1", "New", 2),
            new CustomerRenamed("c1", "Old", 1));

        await act.Should().ThrowAsync<ProjectionAssertionException>().ConfigureAwait(false);
    }

    [Fact]
    public async Task AssertOutOfOrderSafe_WithVersionedStatefulProjection_ShouldPass()
    {
        await ProjectionAssertions.AssertOutOfOrderSafe<VersionedCounter, string, CountedEvent>(
            new AssertionVersionedCountProjection(),
            new CountedEvent("k", 10, 2),
            new CountedEvent("k", 1, 1)).ConfigureAwait(false);
    }

    [Fact]
    public async Task AssertLiveMatchesRebuilt_WithDeterministicProjection_ShouldPass()
    {
        var events = new OrderPlaced[]
        {
            new("o1", 2),
            new("o1", 3),
            new("o2", 1),
        };

        await ProjectionAssertions.AssertLiveMatchesRebuilt<CounterRow, string, OrderPlaced>(
            new AssertionOrderCountProjection(),
            events).ConfigureAwait(false);
    }

    [Fact]
    public async Task AssertLiveMatchesRebuilt_WithNondeterministicProjection_ShouldFail()
    {
        var events = new OrderPlaced[]
        {
            new("o1", 2),
            new("o1", 3),
        };

        var act = () => ProjectionAssertions.AssertLiveMatchesRebuilt<AmbientCounterRow, string, OrderPlaced>(
            new AmbientCountProjection(),
            events);

        await act.Should().ThrowAsync<ProjectionAssertionException>().ConfigureAwait(false);
    }

    private sealed record CustomerRow(string Name, long SourceVersion) : IVersionedReadModel;

    private sealed record VersionedCustomerRow(string Name, long SourceVersion) : IVersionedReadModel;

    private sealed record ImpureCustomerRow(string Name, long SourceVersion) : IVersionedReadModel;

    private sealed record CounterRow(int Count);

    private sealed record AmbientCounterRow(int Count);

    private sealed record VersionedCounter(string Name, int Total, long SourceVersion) : IVersionedReadModel;

    private sealed record CustomerRenamed(string CustomerId, string Name, long Version) : IEvent;

    private sealed record OrderPlaced(string OrderId, int Quantity) : IEvent;

    private sealed record CountedEvent(string Key, int Amount, long Version) : IEvent;

    private sealed class AssertionCustomerProjection : IProjection<CustomerRow, string, CustomerRenamed>
    {
        public IReadOnlyList<ProjectionWrite<CustomerRow, string>> Project(CustomerRenamed message)
        {
            return [new ProjectionWrite<CustomerRow, string>.Upsert(message.CustomerId, new CustomerRow(message.Name, message.Version))];
        }
    }

    private sealed class AssertionVersionedCustomerProjection : IProjection<VersionedCustomerRow, string, CustomerRenamed>
    {
        public IReadOnlyList<ProjectionWrite<VersionedCustomerRow, string>> Project(CustomerRenamed message)
        {
            return [new ProjectionWrite<VersionedCustomerRow, string>.UpsertIfNewer(message.CustomerId, new VersionedCustomerRow(message.Name, message.Version), message.Version)];
        }
    }

    private sealed class ImpureCustomerProjection : IProjection<ImpureCustomerRow, string, CustomerRenamed>
    {
        public IReadOnlyList<ProjectionWrite<ImpureCustomerRow, string>> Project(CustomerRenamed message)
        {
            return [new ProjectionWrite<ImpureCustomerRow, string>.Upsert(message.CustomerId, new ImpureCustomerRow(message.Name + Guid.NewGuid(), message.Version))];
        }
    }

    private sealed class AssertionOrderCountProjection : IStatefulProjection<CounterRow, string, OrderPlaced>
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

    private sealed class AmbientCountProjection : IStatefulProjection<AmbientCounterRow, string, OrderPlaced>
    {
        private int _calls;

        public IReadOnlyList<string> KeysFor(OrderPlaced message)
        {
            return [message.OrderId];
        }

        public AmbientCounterRow? Apply(string key, AmbientCounterRow? current, OrderPlaced message)
        {
            return new AmbientCounterRow((current?.Count ?? 0) + message.Quantity + _calls++);
        }
    }

    private sealed class AssertionVersionedCountProjection : IStatefulProjection<VersionedCounter, string, CountedEvent>
    {
        public IReadOnlyList<string> KeysFor(CountedEvent message)
        {
            return [message.Key];
        }

        public VersionedCounter? Apply(string key, VersionedCounter? current, CountedEvent message)
        {
            return new VersionedCounter(key, (current?.Total ?? 0) + message.Amount, message.Version);
        }
    }
}
