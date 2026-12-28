using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     Ensures the PostgreSQL saga schema exists during host startup when configured to do so.
/// </summary>
public sealed class PostgreSqlSagaSchemaInitializer : IStartupTask
{
    private readonly PostgreSqlSagaStoreRegistration _registration;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlSagaSchemaInitializer" /> that ensures and validates the saga schema named
    ///     by <paramref name="registration" /> during host startup.
    /// </summary>
    /// <param name="registration">The registered PostgreSQL saga store configuration that carries the data source and options to apply.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public PostgreSqlSagaSchemaInitializer(PostgreSqlSagaStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await PostgreSqlSagaSchema.EnsureAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await PostgreSqlSagaSchema.ValidateAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
