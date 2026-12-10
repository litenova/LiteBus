using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Validates that the SQLite recurring leases table matches the current LiteBus schema version.
/// </summary>
public sealed class SqliteRecurringLeaseSchemaDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     The stable probe name reported to operators.
    /// </summary>
    public const string CheckName = "commands.recurring.sqlite.schema";

    /// <summary>
    ///     The registered recurring lease configuration consumed by the probe.
    /// </summary>
    private readonly SqliteRecurringLeaseRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteRecurringLeaseSchemaDiagnosticCheck" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite recurring lease configuration.</param>
    public SqliteRecurringLeaseSchemaDiagnosticCheck(SqliteRecurringLeaseRegistration registration)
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
            await SqliteRecurringLeaseSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "SQLite recurring lease schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = SqliteRecurringLeaseSchema.ComponentName,
                    ["expectedVersion"] = SqliteRecurringLeaseSchema.CurrentSchemaVersion,
                    ["tableName"] = _registration.Options.TableName
                });
        }
        catch (SqliteSchemaDriftException exception)
        {
            return new DiagnosticResult(
                DiagnosticStatus.Unhealthy,
                exception.Message,
                new Dictionary<string, object>
                {
                    ["component"] = SqliteRecurringLeaseSchema.ComponentName,
                    ["expectedVersion"] = SqliteRecurringLeaseSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["tableName"] = _registration.Options.TableName
                });
        }
    }
}
