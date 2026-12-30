using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Auditing.Storage.PostgreSql;

/// <summary>
///     Ensures the PostgreSQL audit schema exists during host startup when configured to do so.
/// </summary>
public sealed class PostgreSqlAuditSchemaInitializer : IStartupTask
{
    private readonly PostgreSqlDataSourceOwner<PostgreSqlAuditModule> _dataSourceOwner;

    private readonly PostgreSqlAuditStoreRegistration _registration;

    /// <summary>
    ///     Creates the schema initializer that runs at host startup when startup schema options enable it.
    /// </summary>
    /// <param name="dataSourceOwner">
    ///     Module data source owner. Depending on it makes the container create the owner when this initializer runs,
    ///     so container disposal disposes a module-owned data source even when no audit record is written.
    /// </param>
    /// <param name="registration">Registered PostgreSQL audit store configuration with its options.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="dataSourceOwner" /> or <paramref name="registration" /> is <see langword="null" />.
    /// </exception>
    public PostgreSqlAuditSchemaInitializer(
        PostgreSqlDataSourceOwner<PostgreSqlAuditModule> dataSourceOwner,
        PostgreSqlAuditStoreRegistration registration)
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
            await PostgreSqlAuditSchema.EnsureAsync(
                    _dataSourceOwner.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await PostgreSqlAuditSchema.ValidateAsync(
                    _dataSourceOwner.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
