using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Creates and validates the idempotency schema during host startup when the registration options enable it.
/// </summary>
public sealed class SqliteIdempotencySchemaInitializer : IStartupTask
{
    private readonly SqliteIdempotencyStoreRegistration _registration;

    /// <summary>
    ///     Creates a startup task that ensures and validates the idempotency schema from the supplied registration.
    /// </summary>
    /// <param name="registration">The registration that supplies the connection factory and idempotency options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public SqliteIdempotencySchemaInitializer(SqliteIdempotencyStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await SqliteIdempotencySchema.EnsureAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await SqliteIdempotencySchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
