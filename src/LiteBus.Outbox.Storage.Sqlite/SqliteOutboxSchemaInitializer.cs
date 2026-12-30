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
    private readonly SqliteOutboxStoreRegistration _registration;

    /// <summary>
    ///     Creates a startup task that creates or validates the outbox schema when startup options enable it.
    /// </summary>
    /// <param name="registration">The registered outbox connection factory and store options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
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
