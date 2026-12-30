using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Inbox.Storage.PostgreSql;

/// <summary>
///     Ensures the PostgreSQL inbox schema exists during host startup when configured to do so.
/// </summary>
public sealed class PostgreSqlInboxSchemaInitializer : IStartupTask
{
    private readonly PostgreSqlInboxStoreRegistration _registration;

    /// <summary>
    ///     Creates the startup task with the configuration that creates the inbox schema.
    /// </summary>
    /// <param name="registration">The data source and options that name the inbox table to create.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public PostgreSqlInboxSchemaInitializer(PostgreSqlInboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await PostgreSqlInboxSchema.EnsureAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await PostgreSqlInboxSchema.ValidateAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
