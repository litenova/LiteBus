using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Ensures the SQLite saga schema exists during host startup when configured to do so.
/// </summary>
public sealed class SqliteSagaSchemaInitializer : IStartupTask
{
    private readonly SqliteSagaStoreRegistration _registration;

    /// <summary>
    ///     Creates a startup task that creates or validates the saga schema when startup options enable it.
    /// </summary>
    /// <param name="registration">The registered saga connection factory and store options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public SqliteSagaSchemaInitializer(SqliteSagaStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await SqliteSagaSchema.EnsureAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await SqliteSagaSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
