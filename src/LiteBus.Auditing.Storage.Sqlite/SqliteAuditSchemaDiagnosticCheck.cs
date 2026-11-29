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

    /// <summary>
    ///     The registered audit store configuration consumed by the probe.
    /// </summary>
    private readonly SqliteAuditStoreRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteAuditSchemaDiagnosticCheck" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite audit store configuration.</param>
    public SqliteAuditSchemaDiagnosticCheck(SqliteAuditStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <summary>
    ///     Gets the stable probe name reported to operators.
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
