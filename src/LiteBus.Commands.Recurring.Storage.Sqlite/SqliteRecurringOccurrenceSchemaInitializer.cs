using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Creates and validates the recurring occurrence schema during host startup when the registration options enable it.
/// </summary>
public sealed class SqliteRecurringOccurrenceSchemaInitializer : IStartupTask
{
    private readonly SqliteRecurringLeaseRegistration _registration;

    /// <summary>
    ///     Creates a startup task that ensures and validates the recurring occurrence schema from the supplied
    ///     registration.
    /// </summary>
    /// <param name="registration">The registration that supplies the connection factory and occurrence options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public SqliteRecurringOccurrenceSchemaInitializer(SqliteRecurringLeaseRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await SqliteRecurringOccurrenceSchema.EnsureAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await SqliteRecurringOccurrenceSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
