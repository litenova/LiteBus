using System.Diagnostics.CodeAnalysis;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Holds;
using LiteBus.Storage.PostgreSql;
using LiteBus.Storage.PostgreSql.Holds;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace LiteBus.ConsumerSmoke;

/// <summary>
///     Resolves the PostgreSQL hold provider registered through <c>UsePostgreSqlHolds</c> and acquires exclusive and
///     shared holds on an open PostgreSQL transaction.
/// </summary>
internal static class PostgreSqlHoldsSmoke
{
    /// <summary>
    ///     Runs the PostgreSQL holds scenario.
    /// </summary>
    /// <param name="connectionString">The PostgreSQL connection string.</param>
    /// <returns>A task that completes when the scenario has passed.</returns>
    internal static async Task RunAsync(string connectionString)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync().ConfigureAwait(false);
        await using var transaction = await connection.BeginTransactionAsync().ConfigureAwait(false);

        var services = new ServiceCollection();
        services.AddSingleton<IPostgreSqlTransactionProvider>(
            new AmbientPostgreSqlTransactionProvider(connection, transaction));
        services.AddLiteBus(registry =>
        {
            registry.UsePostgreSqlHolds();
            registry.AddMessaging(messaging => messaging.UseHolds());
        });

        await using var provider = services.BuildServiceProvider();
        using var scope = provider.CreateScope();
        var holds = scope.ServiceProvider.GetRequiredService<IHoldProvider>();
        Smoke.Expect(holds is PostgreSqlHoldProvider, "UsePostgreSqlHolds resolves the PostgreSQL hold provider");

        var suffix = Guid.NewGuid().ToString("N");
        await using var handle = await holds.AcquireAsync(
            new HoldAcquireRequest(
                [
                    new HoldKey($"smoke-hold-exclusive-{suffix}", HoldMode.Exclusive),
                    new HoldKey($"smoke-hold-shared-{suffix}", HoldMode.Shared)
                ],
                TimeSpan.FromSeconds(5),
                "smoke.hold.conflict")).ConfigureAwait(false);

        await transaction.CommitAsync().ConfigureAwait(false);
    }

    /// <summary>
    ///     Supplies one open connection and its transaction as the ambient pair for the holds scenario.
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
        internal AmbientPostgreSqlTransactionProvider(NpgsqlConnection connection, NpgsqlTransaction transaction)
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
}
