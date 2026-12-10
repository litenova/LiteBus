using System.Diagnostics.CodeAnalysis;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.PostgreSql;
using LiteBus.Storage.PostgreSql.Holds;
using LiteBus.Storage.Testing;
using Npgsql;

namespace LiteBus.Storage.IntegrationTests.PostgreSql;

/// <summary>
///     Runs the shared hold provider contracts against the PostgreSQL advisory-lock provider, plus the
///     missing-transaction failure that only a transaction-bound provider can have.
/// </summary>
public sealed class PostgreSqlHoldProviderContractTests : HoldProviderContractTests, IClassFixture<PostgreSqlFixture>
{
    /// <summary>
    ///     The shared PostgreSQL fixture that owns the test database.
    /// </summary>
    private readonly PostgreSqlFixture _fixture;

    /// <summary>
    ///     Initializes a new instance of the <see cref="PostgreSqlHoldProviderContractTests" /> class.
    /// </summary>
    /// <param name="fixture">The shared PostgreSQL fixture.</param>
    public PostgreSqlHoldProviderContractTests(PostgreSqlFixture fixture)
    {
        _fixture = fixture;
        Skip.IfNot(_fixture.IsAvailable, PostgreSqlFixture.DockerRequiredMessage);
    }

    /// <summary>
    ///     Verifies that acquiring holds without an ambient transaction fails instead of silently skipping them.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AcquireAsync_WhenNoAmbientTransaction_ShouldThrowInvalidOperation()
    {
        var provider = new PostgreSqlHoldProvider(new InactivePostgreSqlTransactionProvider());

        var act = () => provider.AcquireAsync(
            new HoldAcquireRequest(
                [new HoldKey("hold-without-transaction", HoldMode.Exclusive)],
                TimeSpan.FromSeconds(1),
                HoldDeclaration.DefaultConflictRefusalCode),
            CancellationToken.None);

        await act.Should().ThrowAsync<InvalidOperationException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     Verifies that acquiring no keys needs no ambient transaction and returns a releasable handle.
    /// </summary>
    /// <returns>A task that represents the asynchronous test.</returns>
    [SkippableFact]
    public async Task AcquireAsync_WhenKeysEmptyAndNoAmbientTransaction_ShouldReturnReleasableHandle()
    {
        var provider = new PostgreSqlHoldProvider(new InactivePostgreSqlTransactionProvider());

        var handle = await provider.AcquireAsync(
            new HoldAcquireRequest([], TimeSpan.FromSeconds(1), HoldDeclaration.DefaultConflictRefusalCode),
            CancellationToken.None).ConfigureAwait(false);

        await handle.DisposeAsync().ConfigureAwait(false);
    }

    /// <inheritdoc />
    protected override async Task<HoldClient> CreateClientAsync()
    {
        var connection = new NpgsqlConnection(_fixture.ConnectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        var transaction = await connection.BeginTransactionAsync().ConfigureAwait(false);
        var provider = new PostgreSqlHoldProvider(new AmbientPostgreSqlTransactionProvider(connection, transaction));

        return CreateHoldClient(provider, async () =>
        {
            await transaction.DisposeAsync().ConfigureAwait(false);
            await connection.DisposeAsync().ConfigureAwait(false);
        });
    }

    /// <summary>
    ///     Supplies one open connection and its transaction as the ambient pair for one hold client.
    /// </summary>
    private sealed class AmbientPostgreSqlTransactionProvider : IPostgreSqlTransactionProvider
    {
        /// <summary>
        ///     The open connection participating in the unit of work.
        /// </summary>
        private readonly NpgsqlConnection _connection;

        /// <summary>
        ///     The transaction containing the advisory locks.
        /// </summary>
        private readonly NpgsqlTransaction _transaction;

        /// <summary>
        ///     Initializes a new instance of the <see cref="AmbientPostgreSqlTransactionProvider" /> class.
        /// </summary>
        /// <param name="connection">The open connection participating in the unit of work.</param>
        /// <param name="transaction">The transaction containing the advisory locks.</param>
        public AmbientPostgreSqlTransactionProvider(NpgsqlConnection connection, NpgsqlTransaction transaction)
        {
            _connection = connection;
            _transaction = transaction;
        }

        /// <inheritdoc />
        public bool TryGetCurrent(
            [NotNullWhen(true)] out NpgsqlConnection? connection,
            [NotNullWhen(true)] out NpgsqlTransaction? transaction)
        {
            connection = _connection;
            transaction = _transaction;
            return true;
        }
    }

    /// <summary>
    ///     Reports that no connection and transaction are ambient in the current scope.
    /// </summary>
    private sealed class InactivePostgreSqlTransactionProvider : IPostgreSqlTransactionProvider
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
