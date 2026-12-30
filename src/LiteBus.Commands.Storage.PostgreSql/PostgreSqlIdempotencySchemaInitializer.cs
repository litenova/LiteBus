using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Commands.Storage.PostgreSql;

/// <summary>
///     Ensures the PostgreSQL idempotency schema exists during host startup when configured to do so.
/// </summary>
public sealed class PostgreSqlIdempotencySchemaInitializer : IStartupTask
{
    private readonly PostgreSqlIdempotencyStoreRegistration _registration;

    /// <summary>
    ///     Creates the startup task with the configuration that creates the idempotency schema.
    /// </summary>
    /// <param name="registration">The data source and options that name the idempotency table to create.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public PostgreSqlIdempotencySchemaInitializer(PostgreSqlIdempotencyStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await PostgreSqlIdempotencySchema.EnsureAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await PostgreSqlIdempotencySchema.ValidateAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
