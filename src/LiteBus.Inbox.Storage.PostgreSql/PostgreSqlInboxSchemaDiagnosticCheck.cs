using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Inbox.Storage.PostgreSql;

/// <summary>
///     Validates that the PostgreSQL inbox table matches the current LiteBus schema version.
/// </summary>
public sealed class PostgreSqlInboxSchemaDiagnosticCheck : IDiagnosticCheck
{
    private readonly PostgreSqlInboxStoreRegistration _registration;

    /// <summary>
    ///     Creates the check with the inbox store configuration it validates.
    /// </summary>
    /// <param name="registration">The data source and options that name the inbox table to validate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public PostgreSqlInboxSchemaDiagnosticCheck(PostgreSqlInboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <summary>
    ///     Gets the stable probe name reported to operators.
    /// </summary>
    public string Name => "inbox.postgresql.schema";

    /// <inheritdoc />
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await PostgreSqlInboxSchema.ValidateAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "PostgreSQL inbox schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = PostgreSqlSchemaComponents.Inbox,
                    ["expectedVersion"] = PostgreSqlInboxSchema.CurrentSchemaVersion,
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
                    ["component"] = PostgreSqlSchemaComponents.Inbox,
                    ["expectedVersion"] = PostgreSqlInboxSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["schemaName"] = _registration.Options.SchemaName,
                    ["tableName"] = _registration.Options.TableName
                });
        }
    }
}
