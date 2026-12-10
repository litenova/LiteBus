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
    /// <summary>
    ///     The registered saga store configuration consumed during host startup.
    /// </summary>
    private readonly SqliteSagaStoreRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteSagaSchemaInitializer" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite saga store configuration.</param>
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
