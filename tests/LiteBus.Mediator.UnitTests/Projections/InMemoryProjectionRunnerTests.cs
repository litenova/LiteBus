using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Mediator.UnitTests.Projections;

public sealed class InMemoryProjectionRunnerTests
{
    [Fact]
    public async Task RunStatelessAsync_WithFanOutWrites_ShouldUpsertEveryRow()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);
        var projection = new RunnerCustomerProjection();

        var writes = projection.Project(new CustomerRenamed("c1", "North", 1));
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", writes).ConfigureAwait(false);

        store.Load<CustomerRow, string>("c1").Should().Be(new CustomerRow("North", 1));
        store.Load<CustomerRow, string>("c1-default").Should().Be(new CustomerRow("North-default", 1));
    }

    [Fact]
    public async Task RunStatelessAsync_WithSameEventId_ShouldDeduplicateSecondDelivery()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);

        var writes = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("North", 1)) };
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", writes).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", writes).ConfigureAwait(false);

        store.Snapshot<CustomerRow, string>().Should().ContainSingle();
    }

    [Fact]
    public async Task RunStatelessAsync_WithOlderVersion_ShouldKeepNewerRow()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);

        var newer = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.UpsertIfNewer("c1", new CustomerRow("New", 2), 2) };
        var older = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.UpsertIfNewer("c1", new CustomerRow("Old", 1), 1) };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e-new", newer).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e-old", older).ConfigureAwait(false);

        store.Load<CustomerRow, string>("c1").Should().Be(new CustomerRow("New", 2));
    }

    [Fact]
    public async Task RunStatelessAsync_WithDelete_ShouldRemoveRow()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);

        var upsert = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("North", 1)) };
        var delete = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.Delete("c1") };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", upsert).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e2", delete).ConfigureAwait(false);

        store.Load<CustomerRow, string>("c1").Should().BeNull();
    }

    [Fact]
    public async Task RunStatelessAsync_WithDeleteWhere_ShouldRemoveMatchingRowsOnly()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);

        var seed = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.Upsert("keep", new CustomerRow("Keep", 1)),
            new ProjectionWrite<CustomerRow, string>.Upsert("erase", new CustomerRow("Erased", 1)),
        };
        var erase = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.DeleteWhere(row => row.Name == "Erased"),
        };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", seed).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e2", erase).ConfigureAwait(false);

        store.Load<CustomerRow, string>("keep").Should().NotBeNull();
        store.Load<CustomerRow, string>("erase").Should().BeNull();
    }

    [Fact]
    public async Task RunStatelessAsync_WithInsertIfAbsentMissingKey_ShouldInsertRow()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);

        var writes = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.InsertIfAbsent("c1", new CustomerRow("North", 1)) };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", writes).ConfigureAwait(false);

        store.Load<CustomerRow, string>("c1").Should().Be(new CustomerRow("North", 1));
    }

    [Fact]
    public async Task RunStatelessAsync_WithInsertIfAbsentExistingKey_ShouldLeaveRowUntouched()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);
        store.Upsert<CustomerRow, string>("c1", new CustomerRow("South", 5));

        var writes = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.InsertIfAbsent("c1", new CustomerRow("North", 1)) };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", writes).ConfigureAwait(false);

        store.Load<CustomerRow, string>("c1").Should().Be(new CustomerRow("South", 5));
    }

    [Fact]
    public async Task RunStatefulAsync_WithSumProjection_ShouldAccumulateAcrossEvents()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);
        var projection = new RunnerOrderCountProjection();

        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);
        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e2", projection, new OrderPlaced("o1", 3)).ConfigureAwait(false);

        store.Load<CounterRow, string>("o1").Should().Be(new CounterRow(5));
    }

    [Fact]
    public async Task RunStatefulAsync_WithSameEventId_ShouldDeduplicateSecondDelivery()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);
        var projection = new RunnerOrderCountProjection();

        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);
        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);

        store.Load<CounterRow, string>("o1").Should().Be(new CounterRow(2));
    }

    [Fact]
    public async Task RunStatefulAsync_WithNullApplyResult_ShouldDeleteExistingRow()
    {
        var store = new InMemoryProjectionStore();
        var cancelling = new RunnerCancellingProjection();
        var transactor = new InMemoryProjectionRunner(store);
        store.Upsert<CancellingCounterRow, string>("o1", new CancellingCounterRow(2));

        await transactor.RunStatefulAsync<CancellingCounterRow, string, OrderPlaced>("orders", "e1", cancelling, new OrderPlaced("o1", 0)).ConfigureAwait(false);

        store.Load<CancellingCounterRow, string>("o1").Should().BeNull();
    }

    [Fact]
    public async Task RunStatefulAsync_WithStaleVersionedResult_ShouldKeepNewerRow()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);
        var projection = new RunnerVersionedCountProjection();

        await runner.RunStatefulAsync<VersionedCounter, string, CountedEvent>("counters", "e-new", projection, new CountedEvent("k", 10, 2)).ConfigureAwait(false);
        await runner.RunStatefulAsync<VersionedCounter, string, CountedEvent>("counters", "e-old", projection, new CountedEvent("k", 1, 1)).ConfigureAwait(false);

        store.Load<VersionedCounter, string>("k").Should().Be(new VersionedCounter("k", 10, 2));
    }

    [Fact]
    public async Task RunStatefulAsync_WithConcurrencyConflict_ShouldReloadAndRetryApply()
    {
        var store = new ConflictingStore();
        var runner = new InMemoryProjectionRunner(store, new ProjectionOptions { MaxConcurrencyRetries = 3 });
        var projection = new RunnerOrderCountProjection();

        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);

        projection.ApplyCalls.Should().Be(2);
        store.Load<CounterRow, string>("o1").Should().Be(new CounterRow(2));
    }

    [Fact]
    public void Constructor_WithNegativeMaxConcurrencyRetries_ShouldThrow()
    {
        var act = () => new InMemoryProjectionRunner(new InMemoryProjectionStore(), new ProjectionOptions { MaxConcurrencyRetries = -1 });

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    private sealed record CustomerRow(string Name, long SourceVersion) : IVersionedReadModel;

    private sealed record CounterRow(int Count);

    private sealed record CancellingCounterRow(int Count);

    private sealed record VersionedCounter(string Name, int Total, long SourceVersion) : IVersionedReadModel;

    private sealed record CustomerRenamed(string CustomerId, string Name, long Version) : IEvent;

    private sealed record OrderPlaced(string OrderId, int Quantity) : IEvent;

    private sealed record CountedEvent(string Key, int Amount, long Version) : IEvent;

    private sealed class RunnerCustomerProjection : IProjection<CustomerRow, string, CustomerRenamed>
    {
        public IReadOnlyList<ProjectionWrite<CustomerRow, string>> Project(CustomerRenamed message)
        {
            return
            [
                new ProjectionWrite<CustomerRow, string>.UpsertIfNewer(message.CustomerId, new CustomerRow(message.Name, message.Version), message.Version),
                new ProjectionWrite<CustomerRow, string>.UpsertIfNewer(message.CustomerId + "-default", new CustomerRow(message.Name + "-default", message.Version), message.Version),
            ];
        }
    }

    private sealed class RunnerOrderCountProjection : IStatefulProjection<CounterRow, string, OrderPlaced>
    {
        public int ApplyCalls { get; private set; }

        public IReadOnlyList<string> KeysFor(OrderPlaced message)
        {
            return [message.OrderId];
        }

        public CounterRow? Apply(string key, CounterRow? current, OrderPlaced message)
        {
            ApplyCalls++;
            return new CounterRow((current?.Count ?? 0) + message.Quantity);
        }
    }

    private sealed class RunnerCancellingProjection : IStatefulProjection<CancellingCounterRow, string, OrderPlaced>
    {
        public IReadOnlyList<string> KeysFor(OrderPlaced message)
        {
            return [message.OrderId];
        }

        public CancellingCounterRow? Apply(string key, CancellingCounterRow? current, OrderPlaced message)
        {
            return null;
        }
    }

    private sealed class RunnerVersionedCountProjection : IStatefulProjection<VersionedCounter, string, CountedEvent>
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

    private sealed class ConflictingStore : InMemoryProjectionStore
    {
        private bool _conflicted;

        public override void Upsert<TReadModel, TKey>(TKey key, TReadModel value)
        {
            if (!_conflicted)
            {
                _conflicted = true;
                throw new ProjectionConcurrencyException("orders");
            }

            base.Upsert(key, value);
        }
    }
}
