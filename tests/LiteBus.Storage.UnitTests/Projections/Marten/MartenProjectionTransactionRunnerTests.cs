using System.Text.Json;
using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.Marten;
using Marten.Exceptions;

namespace LiteBus.Storage.UnitTests.Projections.Marten;

public sealed class MartenProjectionTransactionRunnerTests
{
    [Fact]
    public async Task RunStatelessAsync_WithFanOutWrites_ShouldUpsertEveryRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);
        var projection = new CustomerProjection();

        var writes = projection.Project(new CustomerRenamed("c1", "North", 1));
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", writes).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().Be(new CustomerRow("North", 1));
        LoadCustomer(database, "c1-default").Should().Be(new CustomerRow("North-default", 1));
        database.Markers.Should().ContainSingle(marker => marker.ProjectionName == "customers" && marker.EventId == "e1");
    }

    [Fact]
    public async Task RunStatelessAsync_WithSameEventId_ShouldDeduplicateSecondDelivery()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        var first = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("First", 1)) };
        var second = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("Second", 1)) };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", first).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", second).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().Be(new CustomerRow("First", 1));
        database.Rows.Should().ContainSingle();
        database.Markers.Should().ContainSingle();
    }

    [Fact]
    public async Task RunStatelessAsync_WithOlderVersion_ShouldKeepNewerRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        var newer = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.UpsertIfNewer("c1", new CustomerRow("New", 2), 2) };
        var older = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.UpsertIfNewer("c1", new CustomerRow("Old", 1), 1) };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e-new", newer).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e-old", older).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().Be(new CustomerRow("New", 2));
    }

    [Fact]
    public async Task RunStatelessAsync_WithNewerVersionAfterOlder_ShouldReplaceRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        var older = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.UpsertIfNewer("c1", new CustomerRow("Old", 1), 1) };
        var newer = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.UpsertIfNewer("c1", new CustomerRow("New", 2), 2) };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e-old", older).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e-new", newer).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().Be(new CustomerRow("New", 2));
    }

    [Fact]
    public async Task RunStatelessAsync_WithDelete_ShouldRemoveRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        var upsert = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("North", 1)) };
        var delete = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.Delete("c1") };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", upsert).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e2", delete).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().BeNull();
    }

    [Fact]
    public async Task RunStatelessAsync_WithDeleteWhere_ShouldRemoveMatchingRowsOnly()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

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

        LoadCustomer(database, "keep").Should().NotBeNull();
        LoadCustomer(database, "erase").Should().BeNull();
    }

    [Fact]
    public async Task RunStatelessAsync_WithDeleteWhereAfterUpsert_ShouldRemoveStagedRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        var writes = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.Upsert("erase", new CustomerRow("Erased", 1)),
            new ProjectionWrite<CustomerRow, string>.DeleteWhere(row => row.Name == "Erased"),
        };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", writes).ConfigureAwait(false);

        LoadCustomer(database, "erase").Should().BeNull();
        database.Rows.Should().BeEmpty();
    }

    [Fact]
    public async Task RunStatelessAsync_WithConcurrentWinner_ShouldDeduplicateLoser()
    {
        var database = new FakeMartenProjectionDatabase();
        var serializer = new FakeProjectionMessageSerializer();
        var runner = new MartenProjectionTransactionRunner(FakeMartenSessionProxy.CreateStore(database), serializer);
        var winner = new MartenProjectionTransactionRunner(FakeMartenSessionProxy.CreateStore(database), serializer);

        var winnerWrites = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("Winner", 1)) };
        var loserWrites = new ProjectionWrite<CustomerRow, string>[] { new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("Loser", 1)) };

        // The winner commits inside the loser's commit, so the loser loses the marker race and returns instead of failing.
        database.OnSaving = _ =>
        {
            database.OnSaving = null;
            winner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", winnerWrites).GetAwaiter().GetResult();
        };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerRenamed>("customers", "e1", loserWrites).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().Be(new CustomerRow("Winner", 1));
        database.Markers.Should().ContainSingle();
    }

    [Fact]
    public async Task RunStatefulAsync_WithSumProjection_ShouldAccumulateAcrossEvents()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);
        var projection = new OrderCountProjection();

        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);
        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e2", projection, new OrderPlaced("o1", 3)).ConfigureAwait(false);

        LoadCounter(database, "o1").Should().Be(new CounterRow(5));
    }

    [Fact]
    public async Task RunStatefulAsync_WithSameEventId_ShouldDeduplicateSecondDelivery()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);
        var projection = new OrderCountProjection();

        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);
        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);

        LoadCounter(database, "o1").Should().Be(new CounterRow(2));
    }

    [Fact]
    public async Task RunStatefulAsync_WithConcurrentWinner_ShouldDeduplicateLoser()
    {
        var database = new FakeMartenProjectionDatabase();
        var serializer = new FakeProjectionMessageSerializer();
        var runner = new MartenProjectionTransactionRunner(FakeMartenSessionProxy.CreateStore(database), serializer);
        var winner = new MartenProjectionTransactionRunner(FakeMartenSessionProxy.CreateStore(database), serializer);
        var projection = new OrderCountProjection();

        database.OnSaving = _ =>
        {
            database.OnSaving = null;
            winner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).GetAwaiter().GetResult();
        };

        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);

        LoadCounter(database, "o1").Should().Be(new CounterRow(2));
        database.Markers.Should().ContainSingle();
    }

    [Fact]
    public async Task RunStatefulAsync_WithNullApplyResult_ShouldDeleteExistingRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);
        var seed = new ProjectionWrite<CounterRow, string>[] { new ProjectionWrite<CounterRow, string>.Upsert("o1", new CounterRow(2)) };

        await runner.RunStatelessAsync<CounterRow, string, OrderPlaced>("orders", "seed", seed).ConfigureAwait(false);
        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", new CancellingProjection(), new OrderPlaced("o1", 0)).ConfigureAwait(false);

        LoadCounter(database, "o1").Should().BeNull();
    }

    [Fact]
    public async Task RunStatefulAsync_WithStaleVersionedResult_ShouldKeepNewerRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);
        var projection = new VersionedCountProjection();

        await runner.RunStatefulAsync<VersionedCounter, string, CountedEvent>("counters", "e-new", projection, new CountedEvent("k", 10, 2)).ConfigureAwait(false);
        await runner.RunStatefulAsync<VersionedCounter, string, CountedEvent>("counters", "e-old", projection, new CountedEvent("k", 1, 1)).ConfigureAwait(false);

        LoadVersionedCounter(database, "k").Should().Be(new VersionedCounter("k", 10, 2));
    }

    [Fact]
    public async Task RunStatefulAsync_WithConcurrencyConflict_ShouldReloadAndRetryApply()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = new MartenProjectionTransactionRunner(
            FakeMartenSessionProxy.CreateStore(database),
            new FakeProjectionMessageSerializer(),
            null,
            new ProjectionOptions { MaxConcurrencyRetries = 3 });
        var projection = new OrderCountProjection();

        database.FailNextSave(new ConcurrentUpdateException(new InvalidOperationException("Concurrent writer committed first.")));

        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);

        projection.ApplyCalls.Should().Be(2);
        LoadCounter(database, "o1").Should().Be(new CounterRow(2));
    }

    [Fact]
    public async Task RunStatefulAsync_WithConcurrentRowUpdate_ShouldReloadAndRetryApply()
    {
        var database = new FakeMartenProjectionDatabase();
        var serializer = new FakeProjectionMessageSerializer();
        var runner = new MartenProjectionTransactionRunner(FakeMartenSessionProxy.CreateStore(database), serializer);
        var winner = new MartenProjectionTransactionRunner(FakeMartenSessionProxy.CreateStore(database), serializer);
        var projection = new OrderCountProjection();

        var seed = new ProjectionWrite<CounterRow, string>[] { new ProjectionWrite<CounterRow, string>.Upsert("o1", new CounterRow(2)) };
        await runner.RunStatelessAsync<CounterRow, string, OrderPlaced>("orders", "seed", seed).ConfigureAwait(false);

        // The winner commits a newer row inside the loser's commit, so the loser's update loses the version race and retries against the winner's row.
        database.OnSaving = _ =>
        {
            database.OnSaving = null;
            winner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e-winner", new OrderCountProjection(), new OrderPlaced("o1", 5)).GetAwaiter().GetResult();
        };

        await runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2)).ConfigureAwait(false);

        projection.ApplyCalls.Should().Be(2);
        LoadCounter(database, "o1").Should().Be(new CounterRow(9));
    }

    [Fact]
    public async Task RunStatefulAsync_WithPersistentConflict_ShouldThrowAfterRetries()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = new MartenProjectionTransactionRunner(
            FakeMartenSessionProxy.CreateStore(database),
            new FakeProjectionMessageSerializer(),
            null,
            new ProjectionOptions { MaxConcurrencyRetries = 1 });
        var projection = new OrderCountProjection();

        database.FailNextSave(new ConcurrentUpdateException(new InvalidOperationException("First conflict.")));
        database.FailNextSave(new ConcurrentUpdateException(new InvalidOperationException("Second conflict.")));

        Func<Task> act = () => runner.RunStatefulAsync<CounterRow, string, OrderPlaced>("orders", "e1", projection, new OrderPlaced("o1", 2));

        await act.Should().ThrowAsync<ProjectionConcurrencyException>().ConfigureAwait(false);
        projection.ApplyCalls.Should().Be(2);
        database.Markers.Should().BeEmpty();
    }

    [Fact]
    public void Constructor_WithNullStore_ShouldThrow()
    {
        var act = () => new MartenProjectionTransactionRunner(null!, new FakeProjectionMessageSerializer());

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Constructor_WithNullSerializer_ShouldThrow()
    {
        var act = () => new MartenProjectionTransactionRunner(FakeMartenSessionProxy.CreateStore(new FakeMartenProjectionDatabase()), null!);

        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Constructor_WithNegativeMaxConcurrencyRetries_ShouldThrow()
    {
        var database = new FakeMartenProjectionDatabase();
        var act = () => new MartenProjectionTransactionRunner(
            FakeMartenSessionProxy.CreateStore(database),
            new FakeProjectionMessageSerializer(),
            null,
            new ProjectionOptions { MaxConcurrencyRetries = -1 });

        act.Should().Throw<ArgumentOutOfRangeException>();
    }

    private static MartenProjectionTransactionRunner CreateRunner(FakeMartenProjectionDatabase database)
    {
        return new MartenProjectionTransactionRunner(
            FakeMartenSessionProxy.CreateStore(database),
            new FakeProjectionMessageSerializer());
    }

    private static CustomerRow? LoadCustomer(FakeMartenProjectionDatabase database, string key)
    {
        var document = database.Rows.SingleOrDefault(row => row.KeyText == key);
        return document is null ? null : JsonSerializer.Deserialize<CustomerRow>(document.DataJson);
    }

    private static CounterRow? LoadCounter(FakeMartenProjectionDatabase database, string key)
    {
        var document = database.Rows.SingleOrDefault(row => row.KeyText == key);
        return document is null ? null : JsonSerializer.Deserialize<CounterRow>(document.DataJson);
    }

    private static VersionedCounter? LoadVersionedCounter(FakeMartenProjectionDatabase database, string key)
    {
        var document = database.Rows.SingleOrDefault(row => row.KeyText == key);
        return document is null ? null : JsonSerializer.Deserialize<VersionedCounter>(document.DataJson);
    }

    private sealed record CustomerRow(string Name, long SourceVersion) : IVersionedReadModel;

    private sealed record CounterRow(int Count);

    private sealed record VersionedCounter(string Name, int Total, long SourceVersion) : IVersionedReadModel;

    private sealed record CustomerRenamed(string CustomerId, string Name, long Version) : IEvent;

    private sealed record OrderPlaced(string OrderId, int Quantity) : IEvent;

    private sealed record CountedEvent(string Key, int Amount, long Version) : IEvent;

    private sealed class CustomerProjection : IProjection<CustomerRow, string, CustomerRenamed>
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

    private sealed class OrderCountProjection : IStatefulProjection<CounterRow, string, OrderPlaced>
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

    private sealed class CancellingProjection : IStatefulProjection<CounterRow, string, OrderPlaced>
    {
        public IReadOnlyList<string> KeysFor(OrderPlaced message)
        {
            return [message.OrderId];
        }

        public CounterRow? Apply(string key, CounterRow? current, OrderPlaced message)
        {
            return null;
        }
    }

    private sealed class VersionedCountProjection : IStatefulProjection<VersionedCounter, string, CountedEvent>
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
