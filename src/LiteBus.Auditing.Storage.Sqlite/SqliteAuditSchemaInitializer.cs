using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Ensures the SQLite audit schema exists during host startup when configured to do so.
/// </summary>
public sealed class SqliteAuditSchemaInitializer : IStartupTask
{
    private readonly SqliteDatabaseOwner<SqliteAuditModule> _databaseOwner;

    private readonly SqliteAuditStoreRegistration _registration;

    /// <summary>
    ///     Creates the schema initializer that runs at host startup when startup schema options enable it.
    /// </summary>
    /// <param name="databaseOwner">
    ///     Module database owner. Depending on it makes the container create the owner when this initializer runs, so
    ///     container disposal disposes a module-owned connection factory even when no audit record is written.
    /// </param>
    /// <param name="registration">Registered SQLite audit store configuration with its options.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="databaseOwner" /> or <paramref name="registration" /> is <see langword="null" />.
    /// </exception>
    public SqliteAuditSchemaInitializer(
        SqliteDatabaseOwner<SqliteAuditModule> databaseOwner,
        SqliteAuditStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(databaseOwner);
        ArgumentNullException.ThrowIfNull(registration);
        _databaseOwner = databaseOwner;
        _registration = registration;
    }

    /// <inheritdoc />
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        if (_registration.Options.EnsureSchemaCreationOnStartup)
        {
            await SqliteAuditSchema.EnsureAsync(
                    _databaseOwner.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_registration.Options.ValidateSchemaCreationOnStartup)
        {
            await SqliteAuditSchema.ValidateAsync(
                    _databaseOwner.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
