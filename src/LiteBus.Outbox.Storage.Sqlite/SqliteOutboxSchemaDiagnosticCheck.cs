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
    private readonly SqliteOutboxStoreRegistration _registration;

    /// <summary>
    ///     Creates a diagnostic check that validates the outbox table against the current schema version.
    /// </summary>
    /// <param name="registration">The registered outbox connection factory and store options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public SqliteOutboxSchemaDiagnosticCheck(SqliteOutboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);

        _registration = registration;
    }

    /// <summary>
    ///     Probe name reported to operators. Always <c>outbox.sqlite.schema</c>.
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
