using System.Diagnostics.CodeAnalysis;
using LiteBus.Messaging;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.PostgreSql;
using LiteBus.Storage.PostgreSql;
using LiteBus.Testing;
using Npgsql;

namespace LiteBus.Storage.IntegrationTests.PostgreSql;

/// <summary>
///     Verifies the scoped PostgreSQL transactional saga store joins the ambient transaction across all six
///     operations and delegates to its fallback store without one.
/// </summary>
public sealed class PostgreSqlTransactionalSagaStoreTests : IClassFixture<PostgreSqlFixture>
{
    /// <summary>
    ///     The shared PostgreSQL fixture that owns the test database.
    /// </summary>
    private readonly PostgreSqlFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlTransactionalSagaStoreTests" /> class.
    /// </summary>
    /// <param name="fixture">The shared PostgreSQL fixture.</param>
    public PostgreSqlTransactionalSagaStoreTests(PostgreSqlFixture fixture)
    {
        _fixture = fixture;
        Skip.IfNot(_fixture.IsAvailable, PostgreSqlFixture.DockerRequiredMessage);
    }

    /// <summary>
    ///     Verifies writes join the ambient transaction on commit and disappear on rollback.
    /// </summary>
    [SkippableFact]
    public async Task SaveAndCompleteCompleteQueryPurge_WhenAmbientTransactionIsActive_ShouldJoinAndRollBackWithIt()
    {
        var options = CreateSagaStoreOptions();
        await PostgreSqlSagaSchema.EnsureAsync(_fixture.DataSource, options).ConfigureAwait(false);

        var serializer = new SystemTextJsonMessageSerializer();
        var provider = new AmbientTransactionProvider();
        var store = new PostgreSqlTransactionalSagaStore(
            _fixture.DataSource,
            provider,
            serializer,
            options,
            TransactionalWriteMode.RequireActiveTransaction);
        var completing = CreateCorrelation("order-ambient-complete");
        var completingOnly = CreateCorrelation("order-ambient-complete-only");

        var connection = await _fixture.DataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            provider.Connection = connection;
            var transaction = await connection.BeginTransactionAsync().ConfigureAwait(false);
            await using (transaction.ConfigureAwait(false))
            {
                provider.Transaction = transaction;

                await store.SaveAndCompleteAsync(
                    SagaSaveItem<TestSagaState>.From(completing, new TestSagaState { Step = 1 }, 0),
                    CancellationToken.None).ConfigureAwait(false);
                await store.SaveAsync(
                    SagaSaveItem<TestSagaState>.From(completingOnly, new TestSagaState { Step = 1 }, 0),
                    CancellationToken.None).ConfigureAwait(false);
                await store.CompleteAsync(
                    SagaCompleteItem.From(completingOnly, 1),
                    CancellationToken.None).ConfigureAwait(false);

                var staged = await store.LoadAsync<TestSagaState>(completing, CancellationToken.None)
                    .ConfigureAwait(false);
                staged.Should().NotBeNull();
                staged!.Status.Should().Be(SagaStatus.Completed);

                var queried = await store.QueryAsync(
                    new SagaQueryFilter { SagaDefinitionId = "orders", Take = 10 },
                    CancellationToken.None).ConfigureAwait(false);
                queried.Should().HaveCount(2);

                var purged = await store.PurgeAsync(
                    new SagaPurgeFilter { SagaDefinitionId = "orders", CorrelationId = completing.CorrelationId },
                    CancellationToken.None).ConfigureAwait(false);
                purged.Should().Be(1);

                await transaction.CommitAsync().ConfigureAwait(false);
            }

            provider.Connection = null;
            provider.Transaction = null;
        }

        var singleton = new PostgreSqlSagaStore(_fixture.DataSource, serializer, options);
        var committed = await singleton.LoadAsync<TestSagaState>(completingOnly, CancellationToken.None)
            .ConfigureAwait(false);
        committed.Should().NotBeNull();
        committed!.Status.Should().Be(SagaStatus.Completed);
        committed.IsCompleted.Should().BeTrue();

        var purgedCommitted = await singleton.LoadAsync<TestSagaState>(completing, CancellationToken.None)
            .ConfigureAwait(false);
        purgedCommitted.Should().BeNull();

        var rollbackConnection = await _fixture.DataSource.OpenConnectionAsync().ConfigureAwait(false);
        await using (rollbackConnection.ConfigureAwait(false))
        {
            provider.Connection = rollbackConnection;
            var rollbackTransaction = await rollbackConnection.BeginTransactionAsync().ConfigureAwait(false);
            await using (rollbackTransaction.ConfigureAwait(false))
            {
                provider.Transaction = rollbackTransaction;

                var rolledBackCorrelation = CreateCorrelation("order-ambient-rolled-back");
                await store.SaveAsync(
                    SagaSaveItem<TestSagaState>.From(rolledBackCorrelation, new TestSagaState { Step = 1 }, 0),
                    CancellationToken.None).ConfigureAwait(false);
                await rollbackTransaction.RollbackAsync().ConfigureAwait(false);

                provider.Connection = null;
                provider.Transaction = null;
            }
        }

        var rolledBack = await singleton.LoadAsync<TestSagaState>(
            CreateCorrelation("order-ambient-rolled-back"),
            CancellationToken.None).ConfigureAwait(false);
        rolledBack.Should().BeNull();
    }

    /// <summary>
    ///     Verifies immediate-commit fallback persists when no ambient transaction is active.
    /// </summary>
    [SkippableFact]
    public async Task AllOperations_WhenImmediateCommitIsAllowed_ShouldFallBackToSingletonStore()
    {
        var options = CreateSagaStoreOptions();
        await PostgreSqlSagaSchema.EnsureAsync(_fixture.DataSource, options).ConfigureAwait(false);

        var serializer = new SystemTextJsonMessageSerializer();
        var store = new PostgreSqlTransactionalSagaStore(
            _fixture.DataSource,
            new AmbientTransactionProvider(),
            serializer,
            options,
            TransactionalWriteMode.AllowImmediateCommit);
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
    ///     Creates isolated saga store options for one test case.
    /// </summary>
    /// <returns>The store options with a unique table name.</returns>
    private static PostgreSqlSagaStoreOptions CreateSagaStoreOptions()
    {
        return new PostgreSqlSagaStoreOptions
        {
            SchemaName = PostgreSqlTestInfrastructure.TestSchemaName,
            TableName = $"saga_{Guid.NewGuid():N}"
        };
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

    /// <summary>
    ///     Saga state persisted by the PostgreSQL transactional store tests.
    /// </summary>
    private sealed class TestSagaState
    {
        /// <summary>
        ///     Gets or sets the workflow step marker.
        /// </summary>
        public int Step { get; set; }
    }

    /// <summary>
    ///     Transaction provider whose active connection and transaction the test sets directly.
    /// </summary>
    private sealed class AmbientTransactionProvider : IPostgreSqlTransactionProvider
    {
        /// <summary>
        ///     Gets or sets the active connection, or <see langword="null" /> when no transaction is active.
        /// </summary>
        public NpgsqlConnection? Connection { get; set; }

        /// <summary>
        ///     Gets or sets the active transaction.
        /// </summary>
        public NpgsqlTransaction? Transaction { get; set; }

        /// <inheritdoc />
        public bool TryGetCurrent(
            [NotNullWhen(true)] out NpgsqlConnection? connection,
            [NotNullWhen(true)] out NpgsqlTransaction? transaction)
        {
            connection = Connection;
            transaction = Transaction;
            return connection is not null && transaction is not null;
        }
    }
}
