using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Auditing.Storage.PostgreSql;

/// <summary>
///     Validates that the PostgreSQL audit tables match the current LiteBus schema version.
/// </summary>
public sealed class PostgreSqlAuditSchemaDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     The stable probe name reported to operators.
    /// </summary>
    public const string CheckName = "audit.postgresql.schema";

    private readonly PostgreSqlAuditStoreRegistration _registration;

    /// <summary>
    ///     Creates a schema diagnostic check for the PostgreSQL audit store.
    /// </summary>
    /// <param name="registration">Registered PostgreSQL audit store configuration with its data source and options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public PostgreSqlAuditSchemaDiagnosticCheck(PostgreSqlAuditStoreRegistration registration)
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
            await PostgreSqlAuditSchema.ValidateAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "PostgreSQL audit schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = PostgreSqlAuditSchema.ComponentName,
                    ["expectedVersion"] = PostgreSqlAuditSchema.CurrentSchemaVersion,
                    ["schemaName"] = _registration.Options.SchemaName,
                    ["recordsTableName"] = _registration.Options.TableName,
                    ["headsTableName"] = _registration.Options.HeadsTableName,
                    ["checkpointsTableName"] = _registration.Options.CheckpointsTableName
                });
        }
        catch (PostgreSqlSchemaDriftException exception)
        {
            return new DiagnosticResult(
                DiagnosticStatus.Unhealthy,
                exception.Message,
                new Dictionary<string, object>
                {
                    ["component"] = PostgreSqlAuditSchema.ComponentName,
                    ["expectedVersion"] = PostgreSqlAuditSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["schemaName"] = _registration.Options.SchemaName,
                    ["recordsTableName"] = _registration.Options.TableName,
                    ["headsTableName"] = _registration.Options.HeadsTableName,
                    ["checkpointsTableName"] = _registration.Options.CheckpointsTableName
                });
        }
    }
}
