using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Validates that the SQLite saga table matches the current LiteBus schema version.
/// </summary>
public sealed class SqliteSagaSchemaDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     Probe name registered with the host diagnostic manifest. Always <c>saga.sqlite.schema</c>.
    /// </summary>
    public const string CheckName = "saga.sqlite.schema";

    private readonly SqliteSagaStoreRegistration _registration;

    /// <summary>
    ///     Creates a diagnostic check that validates the saga table against the current schema version.
    /// </summary>
    /// <param name="registration">The registered saga connection factory and store options.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public SqliteSagaSchemaDiagnosticCheck(SqliteSagaStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <inheritdoc />
    public string Name => CheckName;

    /// <inheritdoc />
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await SqliteSagaSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "SQLite saga schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = SqliteSchemaComponents.Saga,
                    ["expectedVersion"] = SqliteSagaSchema.CurrentSchemaVersion,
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
                    ["component"] = SqliteSchemaComponents.Saga,
                    ["expectedVersion"] = SqliteSagaSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["tableName"] = _registration.Options.TableName
                });
        }
    }
}
