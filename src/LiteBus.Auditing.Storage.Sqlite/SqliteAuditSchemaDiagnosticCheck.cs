using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Validates that the SQLite audit tables match the current LiteBus schema version.
/// </summary>
public sealed class SqliteAuditSchemaDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     The stable probe name reported to operators.
    /// </summary>
    public const string CheckName = "auditing.sqlite.schema";

    private readonly SqliteAuditStoreRegistration _registration;

    /// <summary>
    ///     Creates a schema diagnostic check for the SQLite audit store.
    /// </summary>
    /// <param name="registration">Registered SQLite audit store configuration with its connection factory and options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public SqliteAuditSchemaDiagnosticCheck(SqliteAuditStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <summary>
    ///     Stable probe name reported to operators. Always <see cref="CheckName" />.
    /// </summary>
    public string Name => CheckName;

    /// <inheritdoc />
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await SqliteAuditSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "SQLite audit schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = SqliteAuditSchema.ComponentName,
                    ["expectedVersion"] = SqliteAuditSchema.CurrentSchemaVersion,
                    ["recordsTableName"] = _registration.Options.TableName,
                    ["headsTableName"] = _registration.Options.HeadsTableName,
                    ["checkpointsTableName"] = _registration.Options.CheckpointsTableName
                });
        }
        catch (SqliteSchemaDriftException exception)
        {
            return new DiagnosticResult(
                DiagnosticStatus.Unhealthy,
                exception.Message,
                new Dictionary<string, object>
                {
                    ["component"] = exception.Component,
                    ["expectedVersion"] = SqliteAuditSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["recordsTableName"] = _registration.Options.TableName,
                    ["headsTableName"] = _registration.Options.HeadsTableName,
                    ["checkpointsTableName"] = _registration.Options.CheckpointsTableName
                });
        }
    }
}
