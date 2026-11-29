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
    /// <summary>
    ///     The database owner resolved so the container creates and later disposes a module-owned connection factory.
    /// </summary>
    private readonly SqliteDatabaseOwner<SqliteAuditModule> _databaseOwner;

    /// <summary>
    ///     The registered audit store configuration consumed during host startup.
    /// </summary>
    private readonly SqliteAuditStoreRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteAuditSchemaInitializer" /> class.
    /// </summary>
    /// <param name="databaseOwner">
    ///     The module's database owner. Depending on it makes the container create the owner when this initializer
    ///     runs, so container disposal disposes a module-owned connection factory even when no audit record is ever
    ///     written.
    /// </param>
    /// <param name="registration">The registered SQLite audit store configuration.</param>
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
