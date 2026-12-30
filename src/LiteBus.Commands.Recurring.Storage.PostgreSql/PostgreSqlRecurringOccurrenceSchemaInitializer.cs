using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Ensures the PostgreSQL recurring occurrence schema exists during host startup when configured to do so.
/// </summary>
public sealed class PostgreSqlRecurringOccurrenceSchemaInitializer : IStartupTask
{
    private readonly PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule> _dataSourceOwner;

    private readonly PostgreSqlRecurringLeaseRegistration _registration;

    /// <summary>
    ///     Creates the startup task with the owner and configuration that create the occurrences schema.
    /// </summary>
    /// <param name="dataSourceOwner">
    ///     The module data source owner. Resolving it creates the owner at startup, so container disposal disposes a
    ///     module-owned data source even when no loop resolves the store.
    /// </param>
    /// <param name="registration">The data source and options that name the occurrences table to create.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSourceOwner" /> or <paramref name="registration" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlRecurringOccurrenceSchemaInitializer(
        PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule> dataSourceOwner,
        PostgreSqlRecurringLeaseRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(dataSourceOwner);
        ArgumentNullException.ThrowIfNull(registration);
        _dataSourceOwner = dataSourceOwner;
        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await PostgreSqlRecurringOccurrenceSchema.EnsureAsync(
                    _dataSourceOwner.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await PostgreSqlRecurringOccurrenceSchema.ValidateAsync(
                    _dataSourceOwner.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
