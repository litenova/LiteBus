using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Outbox.Storage.PostgreSql;

/// <summary>
///     Ensures the PostgreSQL outbox schema exists during host startup when configured to do so.
/// </summary>
public sealed class PostgreSqlOutboxSchemaInitializer : IStartupTask
{
    private readonly PostgreSqlOutboxStoreRegistration _registration;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlOutboxSchemaInitializer" /> that ensures and validates the outbox schema
    ///     named by <paramref name="registration" /> during host startup.
    /// </summary>
    /// <param name="registration">The registered PostgreSQL outbox store configuration that carries the data source and options to apply.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public PostgreSqlOutboxSchemaInitializer(PostgreSqlOutboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await PostgreSqlOutboxSchema.EnsureAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await PostgreSqlOutboxSchema.ValidateAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
