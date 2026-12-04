using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Validates that the SQLite idempotency table matches the current LiteBus schema version.
/// </summary>
public sealed class SqliteIdempotencySchemaDiagnosticCheck : IDiagnosticCheck
{
    /// <summary>
    ///     The stable probe name reported to operators.
    /// </summary>
    public const string CheckName = "commands.idempotency.sqlite.schema";

    /// <summary>
    ///     The registered idempotency store configuration consumed by the probe.
    /// </summary>
    private readonly SqliteIdempotencyStoreRegistration _registration;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteIdempotencySchemaDiagnosticCheck" /> class.
    /// </summary>
    /// <param name="registration">The registered SQLite idempotency store configuration.</param>
    public SqliteIdempotencySchemaDiagnosticCheck(SqliteIdempotencyStoreRegistration registration)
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
            await SqliteIdempotencySchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "SQLite idempotency schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = SqliteIdempotencySchema.ComponentName,
                    ["expectedVersion"] = SqliteIdempotencySchema.CurrentSchemaVersion,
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
                    ["component"] = SqliteIdempotencySchema.ComponentName,
                    ["expectedVersion"] = SqliteIdempotencySchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["tableName"] = _registration.Options.TableName
                });
        }
    }
}
