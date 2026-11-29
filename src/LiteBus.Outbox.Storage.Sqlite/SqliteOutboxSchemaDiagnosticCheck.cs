using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Validates that the SQLite outbox table matches the current LiteBus schema version.
/// </summary>
public sealed class SqliteOutboxSchemaDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     The registered outbox store configuration consumed by the probe.
    /// </summary>
    private readonly SqliteOutboxStoreRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteOutboxSchemaDiagnosticCheck" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite outbox store configuration.</param>
    public SqliteOutboxSchemaDiagnosticCheck(SqliteOutboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        _registration = registration;
    }

    /// <summary>
    ///     Gets the stable probe name reported to operators.
    /// </summary>
    public string Name => "outbox.sqlite.schema";

    /// <inheritdoc />
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await SqliteOutboxSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "SQLite outbox schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = SqliteSchemaComponents.Outbox,
                    ["expectedVersion"] = SqliteOutboxSchema.CurrentSchemaVersion,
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
                    ["component"] = SqliteSchemaComponents.Outbox,
                    ["expectedVersion"] = SqliteOutboxSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["tableName"] = _registration.Options.TableName
                });
        }
    }
}
