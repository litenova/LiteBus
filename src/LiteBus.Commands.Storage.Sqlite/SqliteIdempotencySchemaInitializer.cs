using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Ensures the SQLite idempotency schema exists during host startup when configured to do so.
/// </summary>
public sealed class SqliteIdempotencySchemaInitializer : IStartupTask
{
    /// <summary>
    ///     The registered idempotency store configuration consumed during host startup.
    /// </summary>
    private readonly SqliteIdempotencyStoreRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteIdempotencySchemaInitializer" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite idempotency store configuration.</param>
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
