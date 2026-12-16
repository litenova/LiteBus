using AwesomeAssertions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Enterprise.UnitTests.Projections;

/// <summary>
///     Verifies the in-memory projection store stamps the source-version guard on unconditional and
///     insert-only writes, matching the durable adapters.
/// </summary>
public sealed class InMemoryProjectionSourceVersionTests
{
    /// <summary>
    ///     Confirms an unconditional upsert records its version, so an older guarded write is skipped.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenUpsertStampsVersion_ShouldSkipOlderGuardedWrite()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);

        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e1",
            [new ProjectionWrite<VersionedRow, string>.Upsert("c1", new VersionedRow("New", 5))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e2",
            [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", new VersionedRow("Old", 3), 3)]).ConfigureAwait(false);

        store.Load<VersionedRow, string>("c1").Should().Be(new VersionedRow("New", 5));
        store.TryGetVersion<VersionedRow, string>("c1", out var version).Should().BeTrue();
        version.Should().Be(5);
    }

    /// <summary>
    ///     Confirms an insert-if-absent write records its version, so an older guarded write is skipped.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenInsertIfAbsentStampsVersion_ShouldSkipOlderGuardedWrite()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);

        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e1",
            [new ProjectionWrite<VersionedRow, string>.InsertIfAbsent("c1", new VersionedRow("New", 5))]).ConfigureAwait(false);
        await runner.RunStatelessAsync<VersionedRow, string, Changed>(
            "customers",
            "e2",
            [new ProjectionWrite<VersionedRow, string>.UpsertIfNewer("c1", new VersionedRow("Old", 3), 3)]).ConfigureAwait(false);

        store.Load<VersionedRow, string>("c1").Should().Be(new VersionedRow("New", 5));
    }

    /// <summary>
    ///     Confirms an unconditional upsert carrying a stale version overwrites the row and resets the guard,
    ///     so a guarded write newer than the stale version is applied.
    /// </summary>
    [Fact]
    public async Task RunStatelessAsync_WhenStaleUpsertResetsGuard_ShouldApplyNewerGuardedWrite()
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);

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

        store.Load<VersionedRow, string>("c1").Should().Be(new VersionedRow("Guarded", 3));
    }

    /// <summary>
    ///     Confirms the store records versions for upsert and successful insert-if-absent calls, and that a
    ///     refused insert-if-absent leaves the recorded version untouched.
    /// </summary>
    [Fact]
    public void Store_WhenUnconditionalWritesApply_ShouldRecordVersions()
    {
        var store = new InMemoryProjectionStore();

        store.Upsert("c1", new VersionedRow("New", 5));
        store.TryGetVersion<VersionedRow, string>("c1", out var upsertVersion).Should().BeTrue();
        upsertVersion.Should().Be(5);

        store.TryInsertIfAbsent("c1", new VersionedRow("Other", 9)).Should().BeFalse();
        store.TryGetVersion<VersionedRow, string>("c1", out var refusedVersion).Should().BeTrue();
        refusedVersion.Should().Be(5);

        store.TryInsertIfAbsent("c2", new VersionedRow("Inserted", 7)).Should().BeTrue();
        store.TryGetVersion<VersionedRow, string>("c2", out var insertVersion).Should().BeTrue();
        insertVersion.Should().Be(7);
    }

    /// <summary>
    ///     The versioned read model every case writes.
    /// </summary>
    private sealed record VersionedRow(string Name, long SourceVersion) : IVersionedReadModel;

    /// <summary>
    ///     The event type named by the runner calls.
    /// </summary>
    private sealed record Changed(string Key);
}
