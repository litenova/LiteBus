using System.Text.Json;
using AwesomeAssertions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Projections.Abstractions;
using LiteBus.Projections.Storage.Marten;

namespace LiteBus.Enterprise.UnitTests.Projections;

/// <summary>
///     Verifies the Marten projection runner keeps record and class composite keys distinct and stamps the
///     source-version guard on unconditional and insert-only writes.
/// </summary>
public sealed class MartenProjectionKeyAndVersionTests
{
    /// <summary>
    ///     Confirms two record keys whose <c>ToString()</c> renderings coincide store two distinct rows, and a
    ///     later write for one key updates only its own row.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenRecordKeysShareToStringText_ShouldStoreTwoRows()
    {
        var database = new FakeProjectionsMartenDatabase();
        var runner = CreateRunner(database);
        var first = new CompositeKey("x, B = y", "z");
        var second = new CompositeKey("x", "y, B = z");

        await runner.RunStatelessAsync<VersionedRow, CompositeKey, Changed>(
            "records",
            "e1",
            [new ProjectionWrite<VersionedRow, CompositeKey>.Upsert(first, new VersionedRow("First", 1))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, CompositeKey, Changed>(
            "records",
            "e2",
            [new ProjectionWrite<VersionedRow, CompositeKey>.Upsert(second, new VersionedRow("Second", 1))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, CompositeKey, Changed>(
            "records",
            "e3",
            [new ProjectionWrite<VersionedRow, CompositeKey>.Upsert(first, new VersionedRow("FirstAgain", 2))]).ConfigureAwait(false);

        var rows = LoadRows(database);
        rows.Should().HaveCount(2);
        rows.Select(row => row.Name).Should().BeEquivalentTo(["FirstAgain", "Second"]);
    }

    /// <summary>
    ///     Confirms class keys addressed through public fields store distinct rows per field value.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenClassKeysDifferByField_ShouldStoreDistinctRows()
    {
        var database = new FakeProjectionsMartenDatabase();
        var runner = CreateRunner(database);

        await runner.RunStatelessAsync<VersionedRow, FieldKey, Changed>(
            "fields",
            "e1",
            [new ProjectionWrite<VersionedRow, FieldKey>.Upsert(new FieldKey { A = "x", B = "y" }, new VersionedRow("First", 1))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, FieldKey, Changed>(
            "fields",
            "e2",
            [new ProjectionWrite<VersionedRow, FieldKey>.Upsert(new FieldKey { A = "x", B = "z" }, new VersionedRow("Second", 1))]).ConfigureAwait(false);

        var rows = LoadRows(database);
        rows.Should().HaveCount(2);
        rows.Select(row => row.Name).Should().BeEquivalentTo(["First", "Second"]);
    }

    /// <summary>
    ///     Confirms a composite key nested inside another composite key encodes its inner values, so keys that
    ///     differ only inside the nested key store distinct rows.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenNestedKeyDiffers_ShouldStoreDistinctRows()
    {
        var database = new FakeProjectionsMartenDatabase();
        var runner = CreateRunner(database);

        await runner.RunStatelessAsync<VersionedRow, NestedKey, Changed>(
            "nested",
            "e1",
            [new ProjectionWrite<VersionedRow, NestedKey>.Upsert(new NestedKey(new CompositeKey("a, b", "c"), 1), new VersionedRow("First", 1))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, NestedKey, Changed>(
            "nested",
            "e2",
            [new ProjectionWrite<VersionedRow, NestedKey>.Upsert(new NestedKey(new CompositeKey("a", "b, c"), 1), new VersionedRow("Second", 1))]).ConfigureAwait(false);

        var rows = LoadRows(database);
        rows.Should().HaveCount(2);
        rows.Select(row => row.Name).Should().BeEquivalentTo(["First", "Second"]);
    }

    /// <summary>
    ///     Confirms a null stateless key fails fast instead of writing a shared empty-key row.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenKeyIsNull_ShouldThrow()
    {
        var database = new FakeProjectionsMartenDatabase();
        var runner = CreateRunner(database);
        IReadOnlyList<ProjectionWrite<VersionedRow, string>> writes =
        [
            new ProjectionWrite<VersionedRow, string>.Upsert(null!, new VersionedRow("First", 1)),
        ];

        Func<Task> act = () => runner.RunStatelessAsync<VersionedRow, string, Changed>("customers", "e1", writes);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        database.Rows.Should().BeEmpty();
    }

    /// <summary>
    ///     Confirms an unconditional upsert stores its version as the guard, so an older guarded write is skipped.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenUpsertStampsVersion_ShouldSkipOlderGuardedWrite()
    {
        var database = new FakeProjectionsMartenDatabase();
        var runner = CreateRunner(database);

        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e1",
            [new ProjectionWrite<VersionedRow, string>.Upsert("c1", new VersionedRow("New", 5))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e2",
            [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", new VersionedRow("Old", 3), 3)]).ConfigureAwait(false);

        var document = database.Rows.Should().ContainSingle().Subject;
        document.SourceVersion.Should().Be(5);
        JsonSerializer.Deserialize<VersionedRow>(document.DataJson).Should().Be(new VersionedRow("New", 5));
    }

    /// <summary>
    ///     Confirms an insert-if-absent write stores its version as the guard, so an older guarded write is skipped.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenInsertIfAbsentStampsVersion_ShouldSkipOlderGuardedWrite()
    {
        var database = new FakeProjectionsMartenDatabase();
        var runner = CreateRunner(database);

        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e1",
            [new ProjectionWrite<VersionedRow, string>.InsertIfAbsent("c1", new VersionedRow("New", 5))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e2",
            [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", new VersionedRow("Old", 3), 3)]).ConfigureAwait(false);

        var document = database.Rows.Should().ContainSingle().Subject;
        document.SourceVersion.Should().Be(5);
        JsonSerializer.Deserialize<VersionedRow>(document.DataJson).Should().Be(new VersionedRow("New", 5));
    }

    /// <summary>
    ///     Confirms an unconditional upsert carrying a stale version overwrites the row and resets the guard, so
    ///     a guarded write newer than the stale version is applied.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenStaleUpsertResetsGuard_ShouldApplyNewerGuardedWrite()
    {
        var database = new FakeProjectionsMartenDatabase();
        var runner = CreateRunner(database);

        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e1",
            [new ProjectionWrite<VersionedRow, string>.Upsert("c1", new VersionedRow("New", 5))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e2",
            [new ProjectionWrite<VersionedRow, string>.Upsert("c1", new VersionedRow("Stale", 2))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e3",
            [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", new VersionedRow("Guarded", 3), 3)]).ConfigureAwait(false);

        var document = database.Rows.Should().ContainSingle().Subject;
        document.SourceVersion.Should().Be(3);
        JsonSerializer.Deserialize<VersionedRow>(document.DataJson).Should().Be(new VersionedRow("Guarded", 3));
    }

    /// <summary>
    ///     Creates a runner over one fake database.
    /// </summary>
    /// <param name="database">The fake database to back the runner.</param>
    /// <returns>The runner under test.</returns>
    private static MartenProjectionTransactionRunner CreateRunner(FakeProjectionsMartenDatabase database)
    {
        return new MartenProjectionTransactionRunner(
            FakeProjectionsMartenSessionProxy.CreateStore(database),
            new JsonMessageSerializer());
    }

    /// <summary>
    ///     Loads every stored read-model payload.
    /// </summary>
    /// <param name="database">The fake database holding the rows.</param>
    /// <returns>The deserialized rows.</returns>
    private static List<VersionedRow> LoadRows(FakeProjectionsMartenDatabase database)
    {
        return database.Rows
            .Select(row => JsonSerializer.Deserialize<VersionedRow>(row.DataJson)!)
            .ToList();
    }

    /// <summary>
    ///     The versioned read model every case writes.
    /// </summary>
    private sealed record VersionedRow(string Name, long SourceVersion) : IVersionedReadModel;

    /// <summary>
    ///     The record composite key whose values collide under <c>ToString()</c> rendering.
    /// </summary>
    private sealed record CompositeKey(string A, string B);

    /// <summary>
    ///     The class composite key addressed through public fields.
    /// </summary>
    private sealed class FieldKey
    {
        /// <summary>
        ///     The first key component.
        /// </summary>
        public string A = string.Empty;

        /// <summary>
        ///     The second key component.
        /// </summary>
        public string B = string.Empty;
    }

    /// <summary>
    ///     The composite key holding a nested composite key.
    /// </summary>
    private sealed record NestedKey(CompositeKey Inner, long Stamp);

    /// <summary>
    ///     The event type named by the runner calls.
    /// </summary>
    private sealed record Changed(string Key);

    /// <summary>
    ///     System.Text.Json message serializer for the runner under test.
    /// </summary>
    private sealed class JsonMessageSerializer : IMessageSerializer
    {
        /// <inheritdoc />
        public Task<string> SerializeAsync<TMessage>(TMessage message, CancellationToken cancellationToken = default)
            where TMessage : notnull
        {
            return Task.FromResult(JsonSerializer.Serialize(message));
        }

        /// <inheritdoc />
        public Task<object> DeserializeAsync(Type messageType, string payload, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(JsonSerializer.Deserialize(payload, messageType)!);
        }
    }
}
