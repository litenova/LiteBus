using LiteBus.Projections.Abstractions;

namespace LiteBus.Storage.Testing;

/// <summary>
///     Shared contract tests for projection transaction runners.
/// </summary>
/// <remarks>
///     Derived classes provide a runner over an isolated store for each test case and load read-model rows back
///     through that store, so every adapter proves the same stateless writes, stateful updates, deduplication,
///     and rollback behavior. The read model is a plain class with setters so the relational and document
///     adapters persist it without adapter-specific shapes.
/// </remarks>
public abstract class ProjectionStoreContractTests
{
    /// <summary>
    ///     Creates a projection runner over a store isolated for one test case.
    /// </summary>
    /// <returns>The runner under test, starting empty.</returns>
    protected abstract IProjectionTransactionRunner CreateRunner();

    /// <summary>
    ///     Loads one contract read-model row from the store backing the current runner.
    /// </summary>
    /// <param name="key">The primary key of the row to load.</param>
    /// <returns>The stored row, or <see langword="null" /> when absent.</returns>
    protected abstract Task<ContractReadModel?> LoadAsync(string key);

    /// <summary>
    ///     Verifies a stateless upsert persists the row under its key.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatelessAsync_WhenUpsertIsApplied_ShouldPersistRow()
    {
        var runner = CreateRunner();

        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> writes =
        [
            new ProjectionWrite<ContractReadModel, string>.Upsert("customer-1", Row("customer-1", "Ada", 10, 1)),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-1", writes).ConfigureAwait(false);

        var loaded = await LoadAsync("customer-1").ConfigureAwait(false);
        loaded.Should().NotBeNull();
        loaded!.Name.Should().Be("Ada");
        loaded.Total.Should().Be(10);
        loaded.SourceVersion.Should().Be(1);
    }

    /// <summary>
    ///     Verifies an insert-if-absent write keeps the existing row when the key is already taken.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatelessAsync_WhenInsertIfAbsentKeyIsTaken_ShouldKeepExistingRow()
    {
        var runner = CreateRunner();
        await SeedAsync(runner, "customer-1", "Ada").ConfigureAwait(false);

        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> writes =
        [
            new ProjectionWrite<ContractReadModel, string>.InsertIfAbsent("customer-1", Row("customer-1", "Mallory", 99, 9)),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-2", writes).ConfigureAwait(false);

        var loaded = await LoadAsync("customer-1").ConfigureAwait(false);
        loaded!.Name.Should().Be("Ada");
        loaded.Total.Should().Be(10);
    }

    /// <summary>
    ///     Verifies a delete followed by an upsert for the same key in one write list stores the upserted row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatelessAsync_WhenDeleteThenUpsert_ShouldStoreUpsertedRow()
    {
        var runner = CreateRunner();
        await SeedAsync(runner, "customer-1", "Ada").ConfigureAwait(false);

        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> writes =
        [
            new ProjectionWrite<ContractReadModel, string>.Delete("customer-1"),
            new ProjectionWrite<ContractReadModel, string>.Upsert("customer-1", Row("customer-1", "Grace", 20, 2)),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-2", writes).ConfigureAwait(false);

        var loaded = await LoadAsync("customer-1").ConfigureAwait(false);
        loaded.Should().NotBeNull();
        loaded!.Name.Should().Be("Grace");
        loaded.Total.Should().Be(20);
    }

    /// <summary>
    ///     Verifies a delete followed by an insert-if-absent for the same key in one write list stores the inserted row.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatelessAsync_WhenDeleteThenInsertIfAbsent_ShouldStoreInsertedRow()
    {
        var runner = CreateRunner();
        await SeedAsync(runner, "customer-1", "Ada").ConfigureAwait(false);

        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> writes =
        [
            new ProjectionWrite<ContractReadModel, string>.Delete("customer-1"),
            new ProjectionWrite<ContractReadModel, string>.InsertIfAbsent("customer-1", Row("customer-1", "Grace", 20, 2)),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-2", writes).ConfigureAwait(false);

        var loaded = await LoadAsync("customer-1").ConfigureAwait(false);
        loaded.Should().NotBeNull();
        loaded!.Name.Should().Be("Grace");
    }

    /// <summary>
    ///     Verifies a version-guarded upsert keeps the newer row and later accepts a strictly newer version.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatelessAsync_WhenUpsertIfNewerIsOlder_ShouldKeepNewerRow()
    {
        var runner = CreateRunner();

        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> newer =
        [
            new ProjectionWrite<ContractReadModel, string>.UpsertIfNewer("customer-1", Row("customer-1", "New", 50, 5), 5),
        ];
        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> older =
        [
            new ProjectionWrite<ContractReadModel, string>.UpsertIfNewer("customer-1", Row("customer-1", "Old", 30, 3), 3),
        ];
        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> newest =
        [
            new ProjectionWrite<ContractReadModel, string>.UpsertIfNewer("customer-1", Row("customer-1", "Newest", 70, 7), 7),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-newer", newer).ConfigureAwait(false);
        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-older", older).ConfigureAwait(false);

        var afterOlder = await LoadAsync("customer-1").ConfigureAwait(false);
        afterOlder!.Name.Should().Be("New");
        afterOlder.SourceVersion.Should().Be(5);

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-newest", newest).ConfigureAwait(false);

        var afterNewest = await LoadAsync("customer-1").ConfigureAwait(false);
        afterNewest!.Name.Should().Be("Newest");
        afterNewest.SourceVersion.Should().Be(7);
    }

    /// <summary>
    ///     Verifies a delete-where write removes only rows matching its predicate.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatelessAsync_WhenDeleteWhereMatches_ShouldRemoveOnlyMatchingRows()
    {
        var runner = CreateRunner();

        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> seed =
        [
            new ProjectionWrite<ContractReadModel, string>.Upsert("customer-keep", Row("customer-keep", "Keep", 1, 1)),
            new ProjectionWrite<ContractReadModel, string>.Upsert("customer-erase", Row("customer-erase", "Erased", 1, 1)),
        ];
        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> erase =
        [
            new ProjectionWrite<ContractReadModel, string>.DeleteWhere(row => row.Name == "Erased"),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-seed", seed).ConfigureAwait(false);
        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-erase", erase).ConfigureAwait(false);

        (await LoadAsync("customer-keep").ConfigureAwait(false)).Should().NotBeNull();
        (await LoadAsync("customer-erase").ConfigureAwait(false)).Should().BeNull();
    }

    /// <summary>
    ///     Verifies a stateful event touching several keys updates every keyed row from its current state.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatefulAsync_WhenEventTouchesManyKeys_ShouldUpdateEveryRow()
    {
        var runner = CreateRunner();

        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> seed =
        [
            new ProjectionWrite<ContractReadModel, string>.Upsert("customer-1", Row("customer-1", "Ada", 10, 1)),
            new ProjectionWrite<ContractReadModel, string>.Upsert("customer-2", Row("customer-2", "Bob", 20, 1)),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-seed", seed).ConfigureAwait(false);
        await runner.RunStatefulAsync<ContractReadModel, string, ContractEvent>(
            "contract-customers",
            "event-2",
            new ContractSumProjection(),
            new ContractEvent(["customer-1", "customer-2"], 5, 2)).ConfigureAwait(false);

        var first = await LoadAsync("customer-1").ConfigureAwait(false);
        var second = await LoadAsync("customer-2").ConfigureAwait(false);
        first!.Total.Should().Be(15);
        first.SourceVersion.Should().Be(2);
        second!.Total.Should().Be(25);
        second.SourceVersion.Should().Be(2);
    }

    /// <summary>
    ///     Verifies redelivering one event identifier applies the projection only once, stateless and stateful alike.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunAsync_WhenSameEventIdIsRedelivered_ShouldApplyOnce()
    {
        var runner = CreateRunner();

        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> first =
        [
            new ProjectionWrite<ContractReadModel, string>.Upsert("customer-1", Row("customer-1", "First", 10, 1)),
        ];
        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> second =
        [
            new ProjectionWrite<ContractReadModel, string>.Upsert("customer-1", Row("customer-1", "Second", 20, 2)),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-1", first).ConfigureAwait(false);
        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-1", second).ConfigureAwait(false);

        var afterRedelivery = await LoadAsync("customer-1").ConfigureAwait(false);
        afterRedelivery!.Name.Should().Be("First");

        var projection = new ContractSumProjection();
        var message = new ContractEvent(["customer-1"], 5, 3);

        await runner.RunStatefulAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-2", projection, message).ConfigureAwait(false);
        await runner.RunStatefulAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-2", projection, message).ConfigureAwait(false);

        var afterStatefulRedelivery = await LoadAsync("customer-1").ConfigureAwait(false);
        afterStatefulRedelivery!.Total.Should().Be(15);
    }

    /// <summary>
    ///     Verifies a failing stateful projection leaves no partial writes and does not claim the event.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task RunStatefulAsync_WhenProjectionFails_ShouldRollBackEveryWrite()
    {
        var runner = CreateRunner();
        await SeedAsync(runner, "customer-1", "Ada").ConfigureAwait(false);
        var failing = new ContractSumProjection { ThrowForSecondKey = true };
        var message = new ContractEvent(["customer-1", "customer-2"], 5, 2);

        var act = () => runner.RunStatefulAsync<ContractReadModel, string, ContractEvent>(
            "contract-customers",
            "event-2",
            failing,
            message);

        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        var first = await LoadAsync("customer-1").ConfigureAwait(false);
        first!.Total.Should().Be(10);
        first.SourceVersion.Should().Be(1);
        (await LoadAsync("customer-2").ConfigureAwait(false)).Should().BeNull();

        await runner.RunStatefulAsync<ContractReadModel, string, ContractEvent>(
            "contract-customers",
            "event-2",
            new ContractSumProjection(),
            message).ConfigureAwait(false);

        var retriedFirst = await LoadAsync("customer-1").ConfigureAwait(false);
        var retriedSecond = await LoadAsync("customer-2").ConfigureAwait(false);
        retriedFirst!.Total.Should().Be(15);
        retriedSecond!.Total.Should().Be(5);
    }

    /// <summary>
    ///     Builds one contract read-model row.
    /// </summary>
    /// <param name="key">The primary key of the row.</param>
    /// <param name="name">The display name stored on the row.</param>
    /// <param name="total">The accumulated total stored on the row.</param>
    /// <param name="sourceVersion">The monotonic source version stored on the row.</param>
    /// <returns>The row to write.</returns>
    private static ContractReadModel Row(string key, string name, long total, long sourceVersion)
    {
        return new ContractReadModel
        {
            Key = key,
            Name = name,
            Total = total,
            SourceVersion = sourceVersion,
        };
    }

    /// <summary>
    ///     Seeds one contract row through a stateless upsert.
    /// </summary>
    /// <param name="runner">The runner under test.</param>
    /// <param name="key">The primary key of the seed row.</param>
    /// <param name="name">The display name stored on the seed row.</param>
    /// <returns>A task that represents the asynchronous seed.</returns>
    private static async Task SeedAsync(IProjectionTransactionRunner runner, string key, string name)
    {
        IReadOnlyList<ProjectionWrite<ContractReadModel, string>> seed =
        [
            new ProjectionWrite<ContractReadModel, string>.Upsert(key, Row(key, name, 10, 1)),
        ];

        await runner.RunStatelessAsync<ContractReadModel, string, ContractEvent>("contract-customers", "event-seed", seed).ConfigureAwait(false);
    }

    /// <summary>
    ///     The read-model row every contract case writes: a key, a name, an accumulated total, and a source version.
    /// </summary>
    protected sealed class ContractReadModel : IVersionedReadModel
    {
        /// <summary>
        ///     Gets or sets the primary key of the row.
        /// </summary>
        public string Key { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets the display name stored on the row.
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        ///     Gets or sets the accumulated total stored on the row.
        /// </summary>
        public long Total { get; set; }

        /// <summary>
        ///     Gets or sets the monotonic source version last applied to the row.
        /// </summary>
        public long SourceVersion { get; set; }
    }

    /// <summary>
    ///     The event every contract case projects: the keys it touches, the amount added per key, and its version.
    /// </summary>
    /// <param name="Keys">The row keys the event updates.</param>
    /// <param name="Amount">The amount added to each touched row total.</param>
    /// <param name="Version">The monotonic source version stamped on updated rows.</param>
    protected sealed record ContractEvent(IReadOnlyList<string> Keys, long Amount, long Version);

    /// <summary>
    ///     The pure stateful projection every stateful contract case applies: it adds the event amount to each row total.
    /// </summary>
    private sealed class ContractSumProjection : IStatefulProjection<ContractReadModel, string, ContractEvent>
    {
        /// <summary>
        ///     Gets or sets a value indicating whether the apply for the second key throws instead of updating.
        /// </summary>
        public bool ThrowForSecondKey { get; set; }

        /// <summary>
        ///     Gets the number of apply calls this projection instance has served.
        /// </summary>
        public int ApplyCalls { get; private set; }

        /// <inheritdoc />
        public IReadOnlyList<string> KeysFor(ContractEvent message)
        {
            return message.Keys;
        }

        /// <inheritdoc />
        public ContractReadModel? Apply(string key, ContractReadModel? current, ContractEvent message)
        {
            ApplyCalls++;

            if (ThrowForSecondKey && ApplyCalls == 2)
            {
                throw new InvalidOperationException("Simulated contract projection failure.");
            }

            return new ContractReadModel
            {
                Key = key,
                Name = current?.Name ?? "Created",
                Total = (current?.Total ?? 0) + message.Amount,
                SourceVersion = message.Version,
            };
        }
    }
}
