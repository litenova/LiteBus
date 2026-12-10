using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Ensures the SQLite inbox schema exists during host startup when configured to do so.
/// </summary>
public sealed class SqliteInboxSchemaInitializer : IStartupTask
{
    /// <summary>
    ///     The registered inbox store configuration consumed during host startup.
    /// </summary>
    private readonly SqliteInboxStoreRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteInboxSchemaInitializer" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite inbox store configuration.</param>
    public SqliteInboxSchemaInitializer(SqliteInboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await SqliteInboxSchema.EnsureAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await SqliteInboxSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
