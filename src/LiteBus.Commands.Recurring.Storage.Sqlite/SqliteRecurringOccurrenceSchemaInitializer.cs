using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Ensures the SQLite recurring occurrence schema exists during host startup when configured to do so.
/// </summary>
public sealed class SqliteRecurringOccurrenceSchemaInitializer : IStartupTask
{
    /// <summary>
    ///     The registered recurring lease configuration consumed during host startup.
    /// </summary>
    private readonly SqliteRecurringLeaseRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteRecurringOccurrenceSchemaInitializer" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite recurring lease configuration.</param>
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
