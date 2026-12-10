using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Ensures the SQLite outbox schema exists during host startup when configured to do so.
/// </summary>
public sealed class SqliteOutboxSchemaInitializer : IStartupTask
{
    /// <summary>
    ///     The registered outbox store configuration consumed during host startup.
    /// </summary>
    private readonly SqliteOutboxStoreRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxSchemaInitializer" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite outbox store configuration.</param>
    public SqliteOutboxSchemaInitializer(SqliteOutboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await SqliteOutboxSchema.EnsureAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await SqliteOutboxSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
