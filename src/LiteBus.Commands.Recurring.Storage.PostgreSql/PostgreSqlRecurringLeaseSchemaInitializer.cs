using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Ensures the PostgreSQL recurring lease schema exists during host startup when configured to do so.
/// </summary>
public sealed class PostgreSqlRecurringLeaseSchemaInitializer : IStartupTask
{
    private readonly PostgreSqlDataSourceOwner<PostgreSqlRecurringLeaseModule> _dataSourceOwner;

    private readonly PostgreSqlRecurringLeaseRegistration _registration;

    /// <summary>
    ///     Creates a startup task that creates and validates the configured leases schema at host startup when the
    ///     options enable it.
    /// </summary>
    /// <param name="dataSourceOwner">
    ///     The module data source owner. Resolving it creates the owner at startup, so container disposal disposes a
    ///     module-owned data source even when no loop resolves the lease.
    /// </param>
    /// <param name="registration">The data source and options that name the leases table to create.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSourceOwner" /> or <paramref name="registration" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlRecurringLeaseSchemaInitializer(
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
            await PostgreSqlRecurringLeaseSchema.EnsureAsync(
                    _dataSourceOwner.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await PostgreSqlRecurringLeaseSchema.ValidateAsync(
                    _dataSourceOwner.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
