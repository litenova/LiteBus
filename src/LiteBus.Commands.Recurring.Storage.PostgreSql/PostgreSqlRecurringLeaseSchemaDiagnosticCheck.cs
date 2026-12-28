using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Validates that the PostgreSQL recurring leases table matches the current LiteBus schema version.
/// </summary>
public sealed class PostgreSqlRecurringLeaseSchemaDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     Probe name reported for the PostgreSQL recurring leases schema check: <c>recurring.postgresql.schema</c>.
    /// </summary>
    public const string CheckName = "recurring.postgresql.schema";

    private readonly PostgreSqlRecurringLeaseRegistration _registration;

    /// <summary>
    ///     Creates a check over <paramref name="registration" /> that validates the configured leases table against
    ///     the current schema version.
    /// </summary>
    /// <param name="registration">The data source and options that name the leases table to validate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public PostgreSqlRecurringLeaseSchemaDiagnosticCheck(PostgreSqlRecurringLeaseRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <summary>
    ///     Gets <see cref="CheckName" />.
    /// </summary>
    public string Name => CheckName;

    /// <inheritdoc />
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await PostgreSqlRecurringLeaseSchema.ValidateAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "PostgreSQL recurring lease schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = PostgreSqlRecurringLeaseSchema.ComponentName,
                    ["expectedVersion"] = PostgreSqlRecurringLeaseSchema.CurrentSchemaVersion,
                    ["schemaName"] = _registration.Options.SchemaName,
                    ["tableName"] = _registration.Options.TableName
                });
        }
        catch (PostgreSqlSchemaDriftException exception)
        {
            return new DiagnosticResult(
                DiagnosticStatus.Unhealthy,
                exception.Message,
                new Dictionary<string, object>
                {
                    ["component"] = PostgreSqlRecurringLeaseSchema.ComponentName,
                    ["expectedVersion"] = PostgreSqlRecurringLeaseSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["schemaName"] = _registration.Options.SchemaName,
                    ["tableName"] = _registration.Options.TableName
                });
        }
    }
}
