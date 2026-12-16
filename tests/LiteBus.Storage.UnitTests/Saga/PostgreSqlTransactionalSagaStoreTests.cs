using System.Diagnostics.CodeAnalysis;
using LiteBus.Messaging;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Storage.PostgreSql;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Storage.UnitTests.Saga;

/// <summary>
///     Verifies the scoped PostgreSQL transactional saga store fails closed without an ambient transaction.
/// </summary>
public sealed class PostgreSqlTransactionalSagaStoreTests
{
    /// <summary>
    ///     Verifies every operation without an ambient transaction is rejected in the default require mode.
    /// </summary>
    [Fact]
    public async Task AllOperations_WhenNoAmbientTransactionIsActive_ShouldThrowInvalidOperationException()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var store = new PostgreSqlTransactionalSagaStore(
            null,
            new InactiveTransactionProvider(),
            serializer,
            new PostgreSqlSagaStoreOptions(),
            TransactionalWriteMode.RequireActiveTransaction);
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
    ///     Verifies immediate-commit mode requires a data source for its fallback store.
    /// </summary>
    [Fact]
    public void Constructor_WhenImmediateCommitIsAllowedWithoutDataSource_ShouldThrowArgumentNullException()
    {
        var serializer = new SystemTextJsonMessageSerializer();

        var action = () => new PostgreSqlTransactionalSagaStore(
            null,
            null,
            serializer,
            new PostgreSqlSagaStoreOptions(),
            TransactionalWriteMode.AllowImmediateCommit);

        action.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Verifies query and purge validation runs before the ambient transaction is consulted.
    /// </summary>
    [Fact]
    public async Task QueryAndPurge_WhenFilterIsInvalid_ShouldThrowBeforeFallback()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var store = new PostgreSqlTransactionalSagaStore(
            null,
            new InactiveTransactionProvider(),
            serializer,
            new PostgreSqlSagaStoreOptions(),
            TransactionalWriteMode.RequireActiveTransaction);

        var query = () => store.QueryAsync(new SagaQueryFilter { Take = 0 }, CancellationToken.None);
        await query.Should().ThrowAsync<ArgumentOutOfRangeException>().ConfigureAwait(false);

        var purge = () => store.PurgeAsync(new SagaPurgeFilter(), CancellationToken.None);
        await purge.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies writes are rejected in require mode even when a data source backs the fallback store.
    /// </summary>
    [Fact]
    public async Task Writes_WhenRequireModeHasDataSourceButNoAmbientTransaction_ShouldThrowInvalidOperationException()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        using var dataSource = new NpgsqlDataSourceBuilder(
            "Host=localhost;Port=5432;Database=litebus;Username=litebus;Password=litebus").Build();
        var store = new PostgreSqlTransactionalSagaStore(
            dataSource,
            new InactiveTransactionProvider(),
            serializer,
            new PostgreSqlSagaStoreOptions(),
            TransactionalWriteMode.RequireActiveTransaction);
        var correlation = CreateCorrelation("order-require-with-data-source");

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
    }

    /// <summary>
    ///     Verifies a read without an ambient transaction and without a data source reports the missing read path
    ///     instead of the writes message.
    /// </summary>
    [Fact]
    public async Task LoadAndQuery_WhenRequireModeHasNoDataSource_ShouldThrowReadMessage()
    {
        var serializer = new SystemTextJsonMessageSerializer();
        var store = new PostgreSqlTransactionalSagaStore(
            null,
            new InactiveTransactionProvider(),
            serializer,
            new PostgreSqlSagaStoreOptions(),
            TransactionalWriteMode.RequireActiveTransaction);

        var load = () => store.LoadAsync<TestSagaState>(
            CreateCorrelation("order-require-read"),
            CancellationToken.None);
        await load.Should().ThrowAsync<InvalidOperationException>()
            .WithMessage("Saga reads require*").ConfigureAwait(false);

        var query = () => store.QueryAsync(
            new SagaQueryFilter { SagaDefinitionId = "orders" },
            CancellationToken.None);
        await query.Should().ThrowAsync<InvalidOperationException>()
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
    ///     Transaction provider that never reports an active transaction.
    /// </summary>
    private sealed class InactiveTransactionProvider : IPostgreSqlTransactionProvider
    {
        /// <inheritdoc />
        public bool TryGetCurrent(
            [NotNullWhen(true)] out NpgsqlConnection? connection,
            [NotNullWhen(true)] out NpgsqlTransaction? transaction)
        {
            connection = null;
            transaction = null;
            return false;
        }
    }
}
