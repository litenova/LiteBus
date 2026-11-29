using LiteBus.Inbox;
using LiteBus.Inbox.Storage.InMemory;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.InboxIntegration;
using LiteBus.Saga.Storage.Sqlite;
using LiteBus.Storage.IntegrationTests.Sqlite.Commands;
using LiteBus.Storage.Sqlite;
using LiteBus.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Storage.IntegrationTests.Sqlite.Saga;

/// <summary>
///     Verifies SQLite saga concurrency, module registration, bounded purge, and tenant normalization.
/// </summary>
public sealed class SqliteSagaWalConcurrencyTests
{
    /// <summary>
    ///     Verifies that independent WAL writers at one expected version produce one commit and one clean conflict.
    /// </summary>
    /// <returns>A task that completes after the winning state and losing correlation are asserted.</returns>
    [Fact]
    public async Task SaveAsync_WhenWalWritersRace_ShouldCommitOneAndReportSagaConcurrencyException()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var options = new SqliteSagaStoreOptions();
            var pragmas = CreateWalPragmas();
            var firstFactory = database.CreateFactory(pragmas);
            await using (firstFactory.ConfigureAwait(false))
            {
                var secondFactory = database.CreateFactory(pragmas);
                await using (secondFactory.ConfigureAwait(false))
                {
                    var firstStore = CreateStore(firstFactory, options);
                    var secondStore = CreateStore(secondFactory, options);
                    await SqliteSagaSchema.EnsureAsync(firstFactory, options).ConfigureAwait(false);
                    (await database.ExecuteScalarAsync("PRAGMA journal_mode;").ConfigureAwait(false)).Should().Be("wal");
                    var correlation = CreateCorrelation("wal-save-race", "tenant-a");

                    await firstStore.SaveAsync(
                            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
                            CancellationToken.None)
                        .ConfigureAwait(false);
                    var firstObserved = await firstStore.LoadAsync<TestSagaState>(correlation).ConfigureAwait(false);
                    var secondObserved = await secondStore.LoadAsync<TestSagaState>(correlation).ConfigureAwait(false);
                    firstObserved.Should().NotBeNull();
                    secondObserved.Should().NotBeNull();
                    firstObserved!.Version.Should().Be(1);
                    secondObserved!.Version.Should().Be(1);

                    var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    var firstAttempt = Task.Run(async () =>
                    {
                        await start.Task.ConfigureAwait(false);
                        return await TrySaveAsync(firstStore, correlation, 2, 1).ConfigureAwait(false);
                    });
                    var secondAttempt = Task.Run(async () =>
                    {
                        await start.Task.ConfigureAwait(false);
                        return await TrySaveAsync(secondStore, correlation, 3, 1).ConfigureAwait(false);
                    });
                    start.SetResult();
                    var outcomes = await Task.WhenAll(firstAttempt, secondAttempt).WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(false);

                    outcomes.Count(outcome => outcome.Succeeded).Should().Be(1);
                    outcomes.Count(outcome => outcome.Conflict is not null).Should().Be(1);
                    var conflict = outcomes.Single(outcome => outcome.Conflict is not null).Conflict;
                    conflict!.Correlation.Should().Be(correlation);

                    var loaded = await firstStore.LoadAsync<TestSagaState>(correlation).ConfigureAwait(false);
                    loaded.Should().NotBeNull();
                    loaded!.Version.Should().Be(2);
                    loaded.IsCompleted.Should().BeFalse();
                    loaded.State.Step.Should().Be(outcomes[0].Succeeded ? 2 : 3);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies that UseSqliteStorage registers the SQLite saga store and its application-owned factory.
    /// </summary>
    /// <returns>A task that completes after a saga is saved and loaded through the resolved store.</returns>
    [Fact]
    public async Task UseSqliteStorage_ShouldRegisterTheSqliteSagaStore()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteSagaStoreOptions();
                await SqliteSagaSchema.EnsureAsync(factory, options).ConfigureAwait(false);

                var provider = BuildProvider(factory, options);
                await using (provider.ConfigureAwait(false))
                {
                    var store = provider.GetRequiredService<ISagaStore>();
                    var registration = provider.GetRequiredService<SqliteSagaStoreRegistration>();

                    store.Should().BeOfType<SqliteSagaStore>();
                    registration.ConnectionFactory.Should().BeSameAs(factory);
                    registration.Options.Should().BeSameAs(options);

                    var correlation = CreateCorrelation("di-saga");
                    await store.SaveAsync(
                            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 4 }, 0),
                            CancellationToken.None)
                        .ConfigureAwait(false);
                    var loaded = await store.LoadAsync<TestSagaState>(correlation).ConfigureAwait(false);
                    loaded.Should().NotBeNull();
                    loaded!.State.Step.Should().Be(4);
                    loaded.Version.Should().Be(1);
                }
            }
        }
    }

    /// <summary>
    ///     Verifies null, empty, and whitespace tenant normalization and strict bounded purge batches.
    /// </summary>
    /// <returns>A task that completes after two bounded purge calls remove every row.</returns>
    [Fact]
    public async Task PurgeAsync_WithTake_ShouldBoundBatchesAndNormalizeUnscopedTenants()
    {
        var database = new SqliteTestDatabase();
        await using (database.ConfigureAwait(false))
        {
            var factory = database.CreateFactory();
            await using (factory.ConfigureAwait(false))
            {
                var options = new SqliteSagaStoreOptions();
                var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
                var store = CreateStore(factory, options, clock);
                await SqliteSagaSchema.EnsureAsync(factory, options).ConfigureAwait(false);
                var unscoped = CreateCorrelation("unscoped", tenantId: null);
                var emptyTenant = CreateCorrelation("unscoped", tenantId: string.Empty);
                var whitespaceTenant = CreateCorrelation("unscoped", tenantId: "   ");
                var tenantA = CreateCorrelation("tenant-a-row", tenantId: "tenant-a");
                var tenantB = CreateCorrelation("tenant-b-row", tenantId: "tenant-b");

                await store.SaveAsync(
                        SagaSaveItem<TestSagaState>.From(unscoped, new TestSagaState { Step = 1 }, 0),
                        CancellationToken.None)
                    .ConfigureAwait(false);
                var loadedWithEmpty = await store.LoadAsync<TestSagaState>(emptyTenant).ConfigureAwait(false);
                var loadedWithWhitespace = await store.LoadAsync<TestSagaState>(whitespaceTenant).ConfigureAwait(false);
                loadedWithEmpty.Should().NotBeNull();
                loadedWithWhitespace.Should().NotBeNull();
                loadedWithEmpty!.Version.Should().Be(1);
                loadedWithWhitespace!.Version.Should().Be(1);

                var unscopedRows = await store.QueryAsync(new SagaQueryFilter { TenantId = string.Empty }).ConfigureAwait(false);
                unscopedRows.Should().ContainSingle();
                unscopedRows[0].Correlation.TenantId.Should().BeNull();
                (await CountAsync(
                        database,
                        $"SELECT COUNT(*) FROM {SqliteIdentifier.Quote(options.TableName)} WHERE tenant_id = '';")
                    .ConfigureAwait(false)).Should().Be(1);

                clock.Advance(TimeSpan.FromMinutes(1));
                await store.SaveAsync(
                        SagaSaveItem<TestSagaState>.From(tenantA, new TestSagaState { Step = 2 }, 0),
                        CancellationToken.None)
                    .ConfigureAwait(false);
                clock.Advance(TimeSpan.FromMinutes(1));
                await store.SaveAsync(
                        SagaSaveItem<TestSagaState>.From(tenantB, new TestSagaState { Step = 3 }, 0),
                        CancellationToken.None)
                    .ConfigureAwait(false);
                (await store.QueryAsync(new SagaQueryFilter { TenantId = null }).ConfigureAwait(false)).Should().HaveCount(3);

                var firstRemoved = await store.PurgeAsync(new SagaPurgeFilter { Take = 2 }).ConfigureAwait(false);
                var afterFirst = await store.QueryAsync(new SagaQueryFilter { Take = 10 }).ConfigureAwait(false);
                var secondRemoved = await store.PurgeAsync(new SagaPurgeFilter { Take = 2 }).ConfigureAwait(false);
                var afterSecond = await store.QueryAsync(new SagaQueryFilter { Take = 10 }).ConfigureAwait(false);

                firstRemoved.Should().Be(2);
                afterFirst.Should().ContainSingle();
                secondRemoved.Should().Be(1);
                afterSecond.Should().BeEmpty();
            }
        }
    }

    /// <summary>
    ///     Builds an inbox composition whose saga child uses SQLite storage.
    /// </summary>
    /// <param name="factory">The application-owned connection factory.</param>
    /// <param name="options">The saga table options.</param>
    /// <returns>The configured service provider.</returns>
    private static ServiceProvider BuildProvider(SqliteConnectionFactory factory, SqliteSagaStoreOptions options)
    {
        var services = new ServiceCollection();
        services.AddLiteBus(registry =>
        {
            registry.AddMessaging(_ => { });
            registry.AddInbox(inbox =>
            {
                inbox.UseInMemoryStorage();
                inbox.EnableSaga(saga =>
                {
                    saga.DefineState<TestSagaState>("orders");
                    saga.UseSqliteStorage(sqlite =>
                    {
                        sqlite.UseConnectionFactory(factory);
                        sqlite.UseOptions(options);
                        sqlite.DisableSchemaInitialization();
                    });
                });
            });
        });

        return services.BuildServiceProvider();
    }

    /// <summary>
    ///     Creates a SQLite saga store with the JSON serializer and optional clock.
    /// </summary>
    /// <param name="factory">The connection factory.</param>
    /// <param name="options">The saga table options.</param>
    /// <param name="clock">The optional clock used for create and update timestamps.</param>
    /// <returns>The saga store under test.</returns>
    private static SqliteSagaStore CreateStore(
        SqliteConnectionFactory factory,
        SqliteSagaStoreOptions options,
        TimeProvider? clock = null)
    {
        return new SqliteSagaStore(factory, new SystemTextJsonMessageSerializer(), options, clock);
    }

    /// <summary>
    ///     Attempts one version-checked save and converts the expected conflict into a result.
    /// </summary>
    /// <param name="store">The store used by one worker.</param>
    /// <param name="correlation">The saga correlation both workers update.</param>
    /// <param name="step">The winning state marker for this worker.</param>
    /// <param name="expectedVersion">The version observed before the race.</param>
    /// <returns>The success flag and the conflict, when the worker lost.</returns>
    private static async Task<(bool Succeeded, SagaConcurrencyException? Conflict)> TrySaveAsync(
        SqliteSagaStore store,
        SagaCorrelation correlation,
        int step,
        int expectedVersion)
    {
        try
        {
            await store.SaveAsync(
                    SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = step }, expectedVersion),
                    CancellationToken.None)
                .ConfigureAwait(false);
            return (true, null);
        }
        catch (SagaConcurrencyException exception)
        {
            return (false, exception);
        }
    }

    /// <summary>
    ///     Builds a correlation in the order saga definition.
    /// </summary>
    /// <param name="correlationId">The correlation identifier.</param>
    /// <param name="tenantId">The optional tenant identifier.</param>
    /// <returns>The saga correlation.</returns>
    private static SagaCorrelation CreateCorrelation(string correlationId, string? tenantId = null)
    {
        return new SagaCorrelation
        {
            CorrelationId = correlationId,
            SagaDefinitionId = "orders",
            TenantId = tenantId
        };
    }

    /// <summary>
    ///     Creates retry settings that leave SQLite WAL locking to arbitrate independent writers.
    /// </summary>
    /// <returns>The pragma settings used by worker factories.</returns>
    private static SqlitePragmaOptions CreateWalPragmas()
    {
        return new SqlitePragmaOptions
        {
            JournalMode = SqliteJournalMode.Wal,
            EnableInProcessWriteGate = false,
            BusyTimeoutMs = 10_000,
            MaxRetryAttempts = 20,
            InitialRetryDelay = TimeSpan.FromMilliseconds(5),
            MaxRetryDelay = TimeSpan.FromMilliseconds(100)
        };
    }

    /// <summary>
    ///     Counts rows selected by a statement through an independent connection.
    /// </summary>
    /// <param name="database">The temporary database.</param>
    /// <param name="sql">A statement returning one integer count.</param>
    /// <returns>The selected count.</returns>
    private static async Task<long> CountAsync(SqliteTestDatabase database, string sql)
    {
        var result = await database.ExecuteScalarAsync(sql).ConfigureAwait(false);
        return Convert.ToInt64(result, System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>
    ///     Holds the workflow step round-tripped by the SQLite saga tests.
    /// </summary>
    private sealed class TestSagaState
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="TestSagaState" /> class.
        /// </summary>
        public TestSagaState()
        {
        }

        /// <summary>
        ///     Gets or sets the workflow step persisted by the store.
        /// </summary>
        public int Step { get; set; }
    }
}
