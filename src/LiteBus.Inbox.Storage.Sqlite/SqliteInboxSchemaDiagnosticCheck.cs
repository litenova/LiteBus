using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions.Diagnostics;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Validates that the SQLite inbox table matches the current LiteBus schema version.
/// </summary>
public sealed class SqliteInboxSchemaDiagnosticCheck : IDiagnosticCheck
{
    private readonly SqliteInboxStoreRegistration _registration;

    /// <summary>
    ///     Creates a diagnostic probe that validates the registered inbox schema against the current schema version.
    /// </summary>
    /// <param name="registration">The registration that supplies the connection factory and inbox options to validate.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registration" /> is <see langword="null" />.</exception>
    public SqliteInboxSchemaDiagnosticCheck(SqliteInboxStoreRegistration registration)
    {
        ArgumentNullException.ThrowIfNull(registration);
        _registration = registration;
    }

    /// <summary>
    ///     Gets the probe name registered with the host diagnostic manifest.
    /// </summary>
    public string Name => "inbox.sqlite.schema";

    /// <inheritdoc />
    public async Task<DiagnosticResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await SqliteInboxSchema.ValidateAsync(
                    _registration.ConnectionFactory,
                    _registration.Options,
                    cancellationToken)
                .ConfigureAwait(false);

            return new DiagnosticResult(
                DiagnosticStatus.Healthy,
                "SQLite inbox schema validation succeeded.",
                new Dictionary<string, object>
                {
                    ["component"] = SqliteSchemaComponents.Inbox,
                    ["expectedVersion"] = SqliteInboxSchema.CurrentSchemaVersion,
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
                    ["component"] = SqliteSchemaComponents.Inbox,
                    ["expectedVersion"] = SqliteInboxSchema.CurrentSchemaVersion,
                    ["actualVersion"] = exception.ActualVersion ?? 0,
                    ["tableName"] = _registration.Options.TableName
                });
        }
    }
}
