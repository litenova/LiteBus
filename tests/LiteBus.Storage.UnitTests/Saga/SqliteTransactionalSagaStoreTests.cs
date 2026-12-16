using LiteBus.Messaging;
using LiteBus.Saga;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.Sqlite;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Storage.UnitTests.Saga;

/// <summary>
///     Verifies the scoped SQLite transactional saga store joins the ambient transaction or fails closed.
/// </summary>
public sealed class SqliteTransactionalSagaStoreTests
{
    /// <summary>
    ///     Verifies writes without an ambient transaction are rejected in the default require mode.
    /// </summary>
    [Fact]
    public async Task SaveAsync_WhenNoAmbientTransactionIsActive_ShouldThrowInvalidOperationException()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var store = new SqliteTransactionalSagaStore(
            null,
            null,
            serializer,
            new SqliteSagaStoreOptions(),
            SqliteTransactionalWriteMode.RequireActiveTransaction);
        var correlation = new SagaCorrelation
        {
            CorrelationId = "order-1",
            SagaDefinitionId = "orders"
        };

        var action = () => store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None);

        await action.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies immediate-commit fallback persists through the singleton store when no ambient transaction exists.
    /// </summary>
    [Fact]
    public async Task SaveAsync_WhenImmediateCommitIsAllowed_ShouldFallBackToSingletonStore()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var options = new SqliteSagaStoreOptions();
        await SqliteSagaSchema.EnsureAsync(factory, options).ConfigureAwait(false);

        var serializer = new SystemTextJsonMessageSerializer();
        var store = new SqliteTransactionalSagaStore(
            factory,
            null,
            serializer,
            options,
            SqliteTransactionalWriteMode.AllowImmediateCommit);
        var correlation = new SagaCorrelation
        {
            CorrelationId = "order-2",
            SagaDefinitionId = "orders"
        };

        await store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None).ConfigureAwait(false);

        var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
        loaded.Should().NotBeNull();
        loaded!.State.Step.Should().Be(1);
        loaded.Status.Should().Be(SagaStatus.Running);
    }

    /// <summary>
    ///     Verifies saga writes join the ambient unit-of-work transaction and roll back with it.
    /// </summary>
    [Fact]
    public async Task SaveAsync_WhenAmbientTransactionIsActive_ShouldJoinAndRollBackWithIt()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var options = new SqliteSagaStoreOptions();
        await SqliteSagaSchema.EnsureAsync(factory, options).ConfigureAwait(false);

        var serializer = new SystemTextJsonMessageSerializer();
        var unitOfWork = new SqliteUnitOfWork(factory);
        await using (unitOfWork.ConfigureAwait(false))
        {
            await unitOfWork.BeginAsync().ConfigureAwait(false);

            var store = new SqliteTransactionalSagaStore(
                factory,
                unitOfWork,
                serializer,
                options,
                SqliteTransactionalWriteMode.RequireActiveTransaction);
            var correlation = new SagaCorrelation
            {
                CorrelationId = "order-3",
                SagaDefinitionId = "orders"
            };

            await store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
                CancellationToken.None).ConfigureAwait(false);

            var staged = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            staged.Should().NotBeNull();
            staged!.State.Step.Should().Be(1);

            await unitOfWork.RollbackAsync().ConfigureAwait(false);
            await unitOfWork.BeginAsync().ConfigureAwait(false);

            var rolledBack = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
            rolledBack.Should().BeNull();
        }
    }

    /// <summary>
    ///     Verifies every operation without an ambient transaction is rejected in the default require mode.
    /// </summary>
    [Fact]
    public async Task AllOperations_WhenNoAmbientTransactionIsActive_ShouldThrowInvalidOperationException()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var store = new SqliteTransactionalSagaStore(
            null,
            null,
            serializer,
            new SqliteSagaStoreOptions(),
            SqliteTransactionalWriteMode.RequireActiveTransaction);
        var correlation = CreateCorrelation("order-require-all");

        var load = () => store.LoadAsync<TestSagaState>(correlation, CancellationToken.None);
        await load.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        var save = () => store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None);
        await save.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        var saveAndComplete = () => store.SaveAndCompleteAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None);
        await saveAndComplete.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        var complete = () => store.CompleteAsync(SagaCompleteItem.From(correlation, 1), CancellationToken.None);
        await complete.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        var query = () => store.QueryAsync(
            new SagaQueryFilter { SagaDefinitionId = "orders" },
            CancellationToken.None);
        await query.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);

        var purge = () => store.PurgeAsync(
            new SagaPurgeFilter { SagaDefinitionId = "orders" },
            CancellationToken.None);
        await purge.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
    }


    /// <summary>
    ///     Verifies save-and-complete, completion, query, and purge join the ambient transaction and roll back with it.
    /// </summary>
    [Fact]
    public async Task SaveAndCompleteCompleteQueryPurge_WhenAmbientTransactionIsActive_ShouldJoinAndRollBackWithIt()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var options = new SqliteSagaStoreOptions();
        await SqliteSagaSchema.EnsureAsync(factory, options).ConfigureAwait(false);

        var serializer = new SystemTextJsonMessageSerializer();
        var unitOfWork = new SqliteUnitOfWork(factory);
        await using (unitOfWork.ConfigureAwait(false))
        {
            var store = new SqliteTransactionalSagaStore(
                factory,
                unitOfWork,
                serializer,
                options,
                SqliteTransactionalWriteMode.RequireActiveTransaction);
            var completing = CreateCorrelation("order-ambient-complete");
            var completingOnly = CreateCorrelation("order-ambient-complete-only");

            await unitOfWork.BeginAsync().ConfigureAwait(false);
            await store.SaveAndCompleteAsync(
                SagaSaveItem<TestSagaState>.From(completing, new TestSagaState { Step = 1 }, 0),
                CancellationToken.None).ConfigureAwait(false);
            await store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(completingOnly, new TestSagaState { Step = 1 }, 0),
                CancellationToken.None).ConfigureAwait(false);
            await store.CompleteAsync(
                SagaCompleteItem.From(completingOnly, 1),
                CancellationToken.None).ConfigureAwait(false);

            var stagedCompleted = await store.LoadAsync<TestSagaState>(completing, CancellationToken.None)
                .ConfigureAwait(false);
            stagedCompleted!.Status.Should().Be(SagaStatus.Completed);

            var queried = await store.QueryAsync(
                new SagaQueryFilter { SagaDefinitionId = "orders", Take = 10 },
                CancellationToken.None).ConfigureAwait(false);
            queried.Should().HaveCount(2);

            var purged = await store.PurgeAsync(
                new SagaPurgeFilter { SagaDefinitionId = "orders", CorrelationId = completing.CorrelationId },
                CancellationToken.None).ConfigureAwait(false);
            purged.Should().Be(1);

            await unitOfWork.CommitAsync().ConfigureAwait(false);

            var committed = await new SqliteSagaStore(factory, serializer, options)
                .LoadAsync<TestSagaState>(completingOnly, CancellationToken.None).ConfigureAwait(false);
            committed.Should().NotBeNull();
            committed!.Status.Should().Be(SagaStatus.Completed);
            committed.IsCompleted.Should().BeTrue();

            var purgedCommitted = await new SqliteSagaStore(factory, serializer, options)
                .LoadAsync<TestSagaState>(completing, CancellationToken.None).ConfigureAwait(false);
            purgedCommitted.Should().BeNull();

            await unitOfWork.BeginAsync().ConfigureAwait(false);
            await store.SaveAsync(
                SagaSaveItem<TestSagaState>.From(
                    CreateCorrelation("order-ambient-rolled-back"),
                    new TestSagaState { Step = 1 },
                    0),
                CancellationToken.None).ConfigureAwait(false);
            await unitOfWork.RollbackAsync().ConfigureAwait(false);
            await unitOfWork.BeginAsync().ConfigureAwait(false);

            var rolledBack = await store.LoadAsync<TestSagaState>(
                CreateCorrelation("order-ambient-rolled-back"),
                CancellationToken.None).ConfigureAwait(false);
            rolledBack.Should().BeNull();
        }
    }

    /// <summary>
    ///     Verifies immediate-commit fallback serves save-and-complete, completion, query, and purge with no ambient transaction.
    /// </summary>
    [Fact]
    public async Task SaveAndCompleteCompleteQueryPurge_WhenImmediateCommitIsAllowed_ShouldFallBackToSingletonStore()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var options = new SqliteSagaStoreOptions();
        await SqliteSagaSchema.EnsureAsync(factory, options).ConfigureAwait(false);

        var serializer = new SystemTextJsonMessageSerializer();
        var store = new SqliteTransactionalSagaStore(
            factory,
            null,
            serializer,
            options,
            SqliteTransactionalWriteMode.AllowImmediateCommit);
        var completing = CreateCorrelation("order-fallback-complete");
        var completingOnly = CreateCorrelation("order-fallback-complete-only");

        await store.SaveAndCompleteAsync(
            SagaSaveItem<TestSagaState>.From(completing, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None).ConfigureAwait(false);
        await store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(completingOnly, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None).ConfigureAwait(false);
        await store.CompleteAsync(
            SagaCompleteItem.From(completingOnly, 1),
            CancellationToken.None).ConfigureAwait(false);

        var queried = await store.QueryAsync(
            new SagaQueryFilter { SagaDefinitionId = "orders", IsCompleted = true, Take = 10 },
            CancellationToken.None).ConfigureAwait(false);
        queried.Should().HaveCount(2);

        var purged = await store.PurgeAsync(
            new SagaPurgeFilter { SagaDefinitionId = "orders", CorrelationId = completing.CorrelationId },
            CancellationToken.None).ConfigureAwait(false);
        purged.Should().Be(1);

        var remaining = await store.LoadAsync<TestSagaState>(completingOnly, CancellationToken.None)
            .ConfigureAwait(false);
        remaining.Should().NotBeNull();
        remaining!.IsCompleted.Should().BeTrue();
    }

    /// <summary>
    ///     Verifies writes are rejected in require mode even when a connection factory backs the fallback store,
    ///     and no row is committed by the rejected writes.
    /// </summary>
    [Fact]
    public async Task Writes_WhenRequireModeHasConnectionFactoryButNoAmbientTransaction_ShouldThrowAndPersistNothing()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var options = new SqliteSagaStoreOptions();
        await SqliteSagaSchema.EnsureAsync(factory, options).ConfigureAwait(false);

        var serializer = new SystemTextJsonMessageSerializer();
        var store = new SqliteTransactionalSagaStore(
            factory,
            null,
            serializer,
            options,
            SqliteTransactionalWriteMode.RequireActiveTransaction);
        var correlation = CreateCorrelation("order-require-with-factory");

        var save = () => store.SaveAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None);
        await save.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Saga writes require*").ConfigureAwait(false);

        var saveAndComplete = () => store.SaveAndCompleteAsync(
            SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 1 }, 0),
            CancellationToken.None);
        await saveAndComplete.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Saga writes require*").ConfigureAwait(false);

        var complete = () => store.CompleteAsync(SagaCompleteItem.From(correlation, 1), CancellationToken.None);
        await complete.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Saga writes require*").ConfigureAwait(false);

        var purge = () => store.PurgeAsync(
            new SagaPurgeFilter { SagaDefinitionId = "orders" },
            CancellationToken.None);
        await purge.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Saga writes require*").ConfigureAwait(false);

        var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
        loaded.Should().BeNull();
    }

    /// <summary>
    ///     Verifies reads use the fallback store in require mode when a connection factory was supplied, without an
    ///     ambient transaction.
    /// </summary>
    [Fact]
    public async Task LoadAndQuery_WhenRequireModeHasConnectionFactoryButNoAmbientTransaction_ShouldUseFallbackStore()
    {
        using var factory = new SqliteConnectionFactory("Data Source=:memory:");
        var options = new SqliteSagaStoreOptions();
        await SqliteSagaSchema.EnsureAsync(factory, options).ConfigureAwait(false);

        var serializer = new SystemTextJsonMessageSerializer();
        var correlation = CreateCorrelation("order-require-read-fallback");
        await new SqliteSagaStore(factory, serializer, options)
            .SaveAsync(
                SagaSaveItem<TestSagaState>.From(correlation, new TestSagaState { Step = 7 }, 0),
                CancellationToken.None)
            .ConfigureAwait(false);

        var store = new SqliteTransactionalSagaStore(
            factory,
            null,
            serializer,
            options,
            SqliteTransactionalWriteMode.RequireActiveTransaction);

        var loaded = await store.LoadAsync<TestSagaState>(correlation, CancellationToken.None).ConfigureAwait(false);
        loaded.Should().NotBeNull();
        loaded!.State.Step.Should().Be(7);

        var queried = await store.QueryAsync(
            new SagaQueryFilter { SagaDefinitionId = "orders", Take = 10 },
            CancellationToken.None).ConfigureAwait(false);
        queried.Should().ContainSingle()
            .Which.Correlation.CorrelationId.Should().Be("order-require-read-fallback");
    }

    /// <summary>
    ///     Verifies a read without an ambient transaction and without a connection factory reports the missing read
    ///     path instead of the writes message.
    /// </summary>
    [Fact]
    public async Task Load_WhenRequireModeHasNoConnectionFactory_ShouldThrowReadMessage()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var store = new SqliteTransactionalSagaStore(
            null,
            null,
            serializer,
            new SqliteSagaStoreOptions(),
            SqliteTransactionalWriteMode.RequireActiveTransaction);

        var load = () => store.LoadAsync<TestSagaState>(CreateCorrelation("order-require-read"), CancellationToken.None);

        await load.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Saga reads require*").ConfigureAwait(false);
    }

    /// <summary>
    ///     Creates one correlation in the shared orders saga definition.
    /// </summary>
    /// <param name="correlationId">The correlation identifier.</param>
    /// <returns>The saga correlation.</returns>
    private static SagaCorrelation CreateCorrelation(string correlationId)
    {
        return new SagaCorrelation
        {
            CorrelationId = correlationId,
            SagaDefinitionId = "orders"
        };
    }

    private sealed class TestSagaState
    {
        public int Step { get; set; }
    }
}
