using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Creates and validates the inbox schema during host startup when the registration options enable it.
/// </summary>
public sealed class SqliteInboxSchemaInitializer : IStartupTask
{
    private readonly SqliteInboxStoreRegistration _registration;

    /// <summary>
    ///     Creates a startup task that ensures and validates the inbox schema from the supplied registration.
    /// </summary>
    /// <param name="registration">The registration that supplies the connection factory and inbox options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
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
