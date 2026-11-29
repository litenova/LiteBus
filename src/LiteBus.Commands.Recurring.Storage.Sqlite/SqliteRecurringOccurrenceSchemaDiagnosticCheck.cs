using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Validates that the SQLite recurring occurrences table matches the current LiteBus schema version.
/// </summary>
public sealed class SqliteRecurringOccurrenceSchemaDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     The stable probe name reported to operators.
    /// </summary>
    public const string CheckName = "commands.recurring.sqlite.occurrences";

    /// <summary>
    ///     The registered recurring lease configuration consumed by the probe.
    /// </summary>
    private readonly SqliteRecurringLeaseRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteRecurringOccurrenceSchemaDiagnosticCheck" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite recurring lease configuration.</param>
    public SqliteRecurringOccurrenceSchemaDiagnosticCheck(SqliteRecurringLeaseRegistration registration)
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
            await SqliteRecurringOccurrenceSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "SQLite recurring occurrence schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = SqliteRecurringOccurrenceSchema.ComponentName,
                    ["expectedVersion"] = SqliteRecurringOccurrenceSchema.CurrentSchemaVersion,
                    ["tableName"] = _registration.Options.OccurrenceTableName
                });
        }
        catch (SqliteSchemaDriftException exception)
        {
            return new DiagnosticResult(
                DiagnosticStatus.Unhealthy,
                exception.Message,
                new Dictionary<string, object>
                {
                    ["component"] = SqliteRecurringOccurrenceSchema.ComponentName,
                    ["expectedVersion"] = SqliteRecurringOccurrenceSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["tableName"] = _registration.Options.OccurrenceTableName
                });
        }
    }
}
