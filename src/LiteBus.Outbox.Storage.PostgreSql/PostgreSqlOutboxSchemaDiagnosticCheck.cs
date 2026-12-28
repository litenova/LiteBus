using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Outbox.Storage.PostgreSql;

/// <summary>
///     Validates that the PostgreSQL outbox table matches the current LiteBus schema version.
/// </summary>
public sealed class PostgreSqlOutboxSchemaDiagnosticCheck : IDiagnosticCheck
{
    private readonly PostgreSqlOutboxStoreRegistration _registration;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlOutboxSchemaDiagnosticCheck" /> that validates the outbox table named by
    ///     <paramref name="registration" />.
    /// </summary>
    /// <param name="registration">The registered PostgreSQL outbox store configuration that carries the data source and options to validate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public PostgreSqlOutboxSchemaDiagnosticCheck(PostgreSqlOutboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        _registration = registration;
    }

    /// <summary>
    ///     Stable probe name reported to operators.
    /// </summary>
    public string Name => "outbox.postgresql.schema";

    /// <inheritdoc />
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await PostgreSqlOutboxSchema.ValidateAsync(
                    _registration.DataSource,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "PostgreSQL outbox schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = PostgreSqlSchemaComponents.Outbox,
                    ["expectedVersion"] = PostgreSqlOutboxSchema.CurrentSchemaVersion,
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
                    ["component"] = PostgreSqlSchemaComponents.Outbox,
                    ["expectedVersion"] = PostgreSqlOutboxSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["schemaName"] = _registration.Options.SchemaName,
                    ["tableName"] = _registration.Options.TableName
                });
        }
    }
}
