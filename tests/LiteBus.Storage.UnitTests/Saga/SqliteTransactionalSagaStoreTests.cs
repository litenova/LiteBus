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

    private sealed class TestSagaState
    {
        public int Step { get; set; }
    }
}
