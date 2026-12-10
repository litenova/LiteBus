using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.EntityFrameworkCore;
using LiteBus.Storage.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace LiteBus.Storage.IntegrationTests.EntityFrameworkCore.Saga;

/// <summary>
///     Verifies the Entity Framework Core saga store in-memory round trips, optimistic concurrency, and bounded purge.
/// </summary>
public sealed class EfCoreSagaStoreInMemoryAndConcurrencyTests
{
    /// <summary>
    ///     Confirms an in-memory saga can be saved, loaded, and completed with an advanced version.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task SaveAndCompleteAsync_WithInMemoryProvider_ShouldRoundTripState()
    {
        var store = CreateStore($"litebus-ef-saga-{Guid.NewGuid():N}");
        var correlation = CreateCorrelation("order-memory");

        (await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false)).Should().BeNull();

        await store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None).ConfigureAwait(false);

        var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
        loaded.Should().NotBeNull();
        loaded!.State.Step.Should().Be(1);
        loaded.Version.Should().Be(1);
        loaded.IsCompleted.Should().BeFalse();

        await store.CompleteAsync(SagaCompleteItem.From(correlation, 1), CancellationToken.None).ConfigureAwait(false);

        var completed = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
        completed!.Version.Should().Be(2);
        completed.IsCompleted.Should().BeTrue();
    }

    /// <summary>
    ///     Confirms a stale in-memory save is rejected without changing the committed state.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task SaveAsync_WithStaleExpectedVersion_ShouldThrowConcurrencyException()
    {
        var store = CreateStore($"litebus-ef-saga-{Guid.NewGuid():N}");
        var correlation = CreateCorrelation("order-concurrent");

        await store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None).ConfigureAwait(false);

        var staleSave = () => store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 99 }, 0),
            CancellationToken.None);

        await staleSave.Should().ThrowAsync<SagaConcurrencyException>().ConfigureAwait(false);

        var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
        loaded!.State.Step.Should().Be(1);
        loaded.Version.Should().Be(1);
    }

    /// <summary>
    ///     Confirms a bounded in-memory purge removes only the requested number of oldest rows.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task PurgeAsync_WithTake_ShouldRespectBatchLimit()
    {
        var store = CreateStore($"litebus-ef-saga-{Guid.NewGuid():N}");

        for (var index = 0; index < 5; index++)
        {
            await store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(
                    CreateCorrelation($"order-{index:00}"),
                    new TestSagaState { Step = index },
                    0),
                CancellationToken.None).ConfigureAwait(false);
        }

        (await store.PurgeAsync(new SagaPurgeFilter { Take = 2 }, CancellationToken.None).ConfigureAwait(false)).Should().Be(2);

        var remaining = await store.QueryAsync(new SagaQueryFilter { Take = 10 }, CancellationToken.None).ConfigureAwait(false);
        remaining.Should().HaveCount(3);
    }

    /// <summary>
    ///     Confirms an unbounded in-memory purge is refused before any row is removed.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [Fact]
    public async Task PurgeAsync_WithoutPredicateOrTake_ShouldThrow()
    {
        var store = CreateStore($"litebus-ef-saga-{Guid.NewGuid():N}");
        await store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(
                CreateCorrelation("order-guard"),
                new TestSagaState { Step = 1 },
                0),
            CancellationToken.None).ConfigureAwait(false);

        var purge = () => store.PurgeAsync(new SagaPurgeFilter(), CancellationToken.None);

        await purge.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);

        var remaining = await store.QueryAsync(new SagaQueryFilter { Take = 10 }, CancellationToken.None).ConfigureAwait(false);
        remaining.Should().ContainSingle();
    }

    /// <summary>
    ///     Creates an in-memory saga store over an isolated database.
    /// </summary>
    /// <param name="databaseName">The in-memory database name.</param>
    /// <returns>The configured store.</returns>
    private static ISagaStore CreateStore(string databaseName)
    {
        var options = new EntityFrameworkCoreSagaStoreOptions
        {
            TableName = "saga_states_ef_memory_tests",
            Provider = EfCoreStorageProvider.InMemory
        };

        var builder = new DbContextOptionsBuilder<IntegrationSagaDbContext>()
            .UseInMemoryDatabase(databaseName)
            .ReplaceService<IModelCacheKeyFactory, IntegrationSagaDbContext.ModelCacheKeyFactory>();

        return new EfCoreSagaStore<IntegrationSagaDbContext>(
            token => Task.FromResult(new IntegrationSagaDbContext(
                builder.Options,
                options,
                EfCoreStorageProvider.InMemory)),
            new SystemTextJsonMessageSerializer(),
            options);
    }

    /// <summary>
    ///     Builds a correlation in the test saga definition.
    /// </summary>
    /// <param name="correlationId">The correlation identifier.</param>
    /// <returns>The saga correlation.</returns>
    private static SagaCorrelation CreateCorrelation(string correlationId)
    {
        return new SagaCorrelation
        {
            CorrelationId = correlationId,
            SagaDefinitionId = "orders",
            TenantId = null
        };
    }

    /// <summary>
    ///     Holds the small state snapshot round-tripped by the in-memory saga tests.
    /// </summary>
    private sealed class TestSagaState
    {
        /// <summary>
        ///     Gets or sets the workflow step persisted by the store.
        /// </summary>
        public int Step { get; set; }
    }
}
