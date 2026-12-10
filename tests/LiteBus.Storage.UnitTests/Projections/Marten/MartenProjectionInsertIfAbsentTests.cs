using System.Text.Json;
using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.Marten;

namespace LiteBus.Storage.UnitTests.Projections.Marten;

public sealed class MartenProjectionInsertIfAbsentTests
{
    [Fact]
    public async Task RunStatelessAsync_WithInsertIfAbsentOnFreeKey_ShouldInsertRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        var writes = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.InsertIfAbsent("c1", new CustomerRow("North", 1)),
        };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerImported>("customers", "e1", writes).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().Be(new CustomerRow("North", 1));
        database.Markers.Should().ContainSingle();
    }

    [Fact]
    public async Task RunStatelessAsync_WithInsertIfAbsentOnTakenKey_ShouldKeepExistingRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        var seed = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("First", 1)),
        };

        var redelivered = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.InsertIfAbsent("c1", new CustomerRow("Second", 2)),
        };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerImported>("customers", "e-seed", seed).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerImported>("customers", "e-redelivered", redelivered).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().Be(new CustomerRow("First", 1));
        database.Markers.Should().HaveCount(2);
    }

    [Fact]
    public async Task RunStatelessAsync_WithDeleteThenInsertInBatch_ShouldStoreInsertedRow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        var seed = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("Old", 1)),
        };

        var writes = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.Delete("c1"),
            new ProjectionWrite<CustomerRow, string>.InsertIfAbsent("c1", new CustomerRow("New", 2)),
        };

        await runner.RunStatelessAsync<CustomerRow, string, CustomerImported>("customers", "e-seed", seed).ConfigureAwait(false);
        await runner.RunStatelessAsync<CustomerRow, string, CustomerImported>("customers", "e-replace", writes).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().Be(new CustomerRow("New", 2));
    }

    [Fact]
    public async Task RunStatelessAsync_WithNullInsertValue_ShouldThrow()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        var writes = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.InsertIfAbsent("c1", null!),
        };

        var act = () => runner.RunStatelessAsync<CustomerRow, string, CustomerImported>("customers", "e1", writes);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        database.Rows.Should().BeEmpty();
        database.Markers.Should().BeEmpty();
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

    private sealed record CustomerRow(string Name, long SourceVersion) : IVersionedReadModel;

    private sealed record CustomerImported(string CustomerId, string Name, long Version) : IEvent;
}
