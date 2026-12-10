using System.Text.Json;
using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.Marten;
using Marten.Exceptions;

namespace LiteBus.Storage.UnitTests.Projections.Marten;

/// <summary>
///     Verifies the Marten projection runner keeps tuple and array keys distinct and retries stateless conflicts.
/// </summary>
public sealed class MartenProjectionCompositeKeyTests
{
    /// <summary>
    ///     Confirms tuple keys whose components shift a comma store two distinct rows.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WithTupleKeysSharingCommaText_ShouldStoreTwoRows()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        ProjectionWrite<TupleRow, (string, string)>[] first =
        [
            new ProjectionWrite<TupleRow, (string, string)>.Upsert(("a, b", "c"), new TupleRow("a, b", "c", "First")),
        ];
        ProjectionWrite<TupleRow, (string, string)>[] second =
        [
            new ProjectionWrite<TupleRow, (string, string)>.Upsert(("a", "b, c"), new TupleRow("a", "b, c", "Second")),
        ];

        await runner.RunStatelessAsync<TupleRow, (string, string), CompositeChanged>("tuples", "e1", first).ConfigureAwait(false);
        await runner.RunStatelessAsync<TupleRow, (string, string), CompositeChanged>("tuples", "e2", second).ConfigureAwait(false);

        var rows = LoadRows(database, typeof(TupleRow));
        rows.Should().HaveCount(2);
        rows.Select(row => row.Name).Should().BeEquivalentTo(["First", "Second"]);
    }

    /// <summary>
    ///     Confirms array keys with different contents store distinct rows instead of one collapsed row.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WithArrayKeys_ShouldStoreDistinctRows()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);

        ProjectionWrite<ArrayRow, object[]>[] first =
        [
            new ProjectionWrite<ArrayRow, object[]>.Upsert(["x", "y"], new ArrayRow("First", 1)),
        ];
        ProjectionWrite<ArrayRow, object[]>[] second =
        [
            new ProjectionWrite<ArrayRow, object[]>.Upsert(["z"], new ArrayRow("Second", 2)),
        ];
        ProjectionWrite<ArrayRow, object[]>[] redelivered =
        [
            new ProjectionWrite<ArrayRow, object[]>.Upsert(["x", "y"], new ArrayRow("FirstAgain", 3)),
        ];

        await runner.RunStatelessAsync<ArrayRow, object[], CompositeChanged>("arrays", "e1", first).ConfigureAwait(false);
        await runner.RunStatelessAsync<ArrayRow, object[], CompositeChanged>("arrays", "e2", second).ConfigureAwait(false);
        await runner.RunStatelessAsync<ArrayRow, object[], CompositeChanged>("arrays", "e3", redelivered).ConfigureAwait(false);

        var rows = LoadArrayRows(database, typeof(ArrayRow));
        rows.Should().HaveCount(2);
        rows.Select(row => row.Name).Should().BeEquivalentTo(["FirstAgain", "Second"]);
    }

    /// <summary>
    ///     Confirms a stateless projection whose first commit loses a concurrency race retries and commits.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WithConcurrencyConflictOnce_ShouldRetryAndCommit()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = CreateRunner(database);
        var writes = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("North", 1)),
        };

        database.FailNextSave(new ConcurrentUpdateException(new InvalidOperationException("Concurrent writer committed first.")));

        await runner.RunStatelessAsync<CustomerRow, string, CompositeChanged>("customers", "e1", writes).ConfigureAwait(false);

        LoadCustomer(database, "c1").Should().Be(new CustomerRow("North", 1));
        database.Markers.Should().ContainSingle();
    }

    /// <summary>
    ///     Confirms a stateless conflict that outlasts the retry budget fails without committing rows or markers.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WithPersistentConflict_ShouldThrowAfterRetries()
    {
        var database = new FakeMartenProjectionDatabase();
        var runner = new MartenProjectionTransactionRunner(
            FakeMartenSessionProxy.CreateStore(database),
            new FakeProjectionMessageSerializer(),
            null,
            new ProjectionOptions { MaxConcurrencyRetries = 1 });
        var writes = new ProjectionWrite<CustomerRow, string>[]
        {
            new ProjectionWrite<CustomerRow, string>.Upsert("c1", new CustomerRow("North", 1)),
        };

        database.FailNextSave(new ConcurrentUpdateException(new InvalidOperationException("First conflict.")));
        database.FailNextSave(new ConcurrentUpdateException(new InvalidOperationException("Second conflict.")));

        Func<Task> act = () => runner.RunStatelessAsync<CustomerRow, string, CompositeChanged>("customers", "e1", writes);

        await act.Should().ThrowAsync<ProjectionConcurrencyException>().ConfigureAwait(false);
        database.Rows.Should().BeEmpty();
        database.Markers.Should().BeEmpty();
    }

    private static MartenProjectionTransactionRunner CreateRunner(FakeMartenProjectionDatabase database)
    {
        return new MartenProjectionTransactionRunner(
            FakeMartenSessionProxy.CreateStore(database),
            new FakeProjectionMessageSerializer());
    }

    private static List<TupleRow> LoadRows(FakeMartenProjectionDatabase database, Type readModelType)
    {
        var typeName = readModelType.AssemblyQualifiedName!;
        return database.Rows
            .Where(row => row.ReadModelType == typeName)
            .Select(row => JsonSerializer.Deserialize<TupleRow>(row.DataJson)!)
            .ToList();
    }

    private static List<ArrayRow> LoadArrayRows(FakeMartenProjectionDatabase database, Type readModelType)
    {
        var typeName = readModelType.AssemblyQualifiedName!;
        return database.Rows
            .Where(row => row.ReadModelType == typeName)
            .Select(row => JsonSerializer.Deserialize<ArrayRow>(row.DataJson)!)
            .ToList();
    }

    private static CustomerRow? LoadCustomer(FakeMartenProjectionDatabase database, string key)
    {
        var document = database.Rows.SingleOrDefault(row => row.KeyText == key);
        return document is null ? null : JsonSerializer.Deserialize<CustomerRow>(document.DataJson);
    }

    private sealed record TupleRow(string First, string Second, string Name);

    private sealed record ArrayRow(string Name, long SourceVersion);

    private sealed record CustomerRow(string Name, long SourceVersion);

    private sealed record CompositeChanged(string Key) : IEvent;
}
