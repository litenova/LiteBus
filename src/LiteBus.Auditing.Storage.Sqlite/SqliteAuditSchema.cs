using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Creates and validates the SQLite audit schema used by <see cref="SqliteAuditChainStore{TDocument}" />.
/// </summary>
/// <remarks>
///     <para>
///         LiteBus supports three schema ownership models:
///     </para>
///     <list type="number">
///         <item>
///             <description>
///                 <strong>Migration-owned (recommended for production).</strong> Copy the SQL files listed in
///                 <see cref="SqlFiles" /> or call <see cref="GetCreateScript(SqliteAuditStoreOptions?)" /> in your
///                 migration pipeline.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Explicit bootstrap.</strong> Call
///                 <see cref="EnsureAsync(SqliteConnectionFactory, SqliteAuditStoreOptions?, CancellationToken)" />
///                 during application startup or a deploy job.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Opt-in host bootstrap.</strong> Set
///                 <see cref="SqliteAuditStoreOptions.EnsureSchemaCreationOnStartup" /> to <see langword="true" /> and
///                 register the SQLite audit module.
///             </description>
///         </item>
///     </list>
///     <para>
///         The audit schema uses version 1. Its records table holds staged and linked documents ordered monotonically
///         by <c>staged_order</c> (<c>INTEGER PRIMARY KEY AUTOINCREMENT</c>) and keyed by unique <c>document_key</c>,
///         its heads table holds one row per chain segment with the conditional-write version, and its checkpoints
///         table holds stored checkpoints with their publish state.
///     </para>
/// </remarks>
public static class SqliteAuditSchema
{
    /// <summary>
    ///     Gets the audit tables schema version implemented by this package release.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    ///     Gets the primary component name recorded in the schema version metadata table.
    /// </summary>
    public const string ComponentName = SqliteSchemaComponents.AuditRecords;

    /// <summary>
    ///     Gets the canonical SQL files shipped with the audit SQLite package.
    /// </summary>
    /// <remarks>
    ///     Paths are relative to the repository root, for example
    ///     <c>src/LiteBus.Auditing.Storage.Sqlite/Sql/audit/v1/create.sql</c>. Replace
    ///     <c>{{TokenName}}</c> placeholders with quoted identifiers for your table names before running the scripts
    ///     manually, or call <see cref="GetCreateScript(SqliteAuditStoreOptions?)" /> to render them.
    /// </remarks>
    public static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles => SqliteAuditSchemaScripts.SqlFiles;

    /// <summary>
    ///     Returns the SQL script that creates the current audit tables, indexes, metadata table, and optional
    ///     append-only triggers.
    /// </summary>
    /// <param name="options">The table and metadata options. Defaults create the <c>litebus_audit_*</c> tables.</param>
    /// <returns>The canonical create script for <see cref="CurrentSchemaVersion" />.</returns>
    public static string GetCreateScript(SqliteAuditStoreOptions? options = null)
    {
        return SqliteAuditSchemaScripts.GetCreateScript(options);
    }

    /// <summary>
    ///     Creates the audit schema when required.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The table and metadata options.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when the schema reaches the expected version.</returns>
    public static async Task EnsureAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteAuditStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteAuditStoreOptions();
        options.Validate();

        await SqliteSchemaManager.EnsureAsync(
                connectionFactory,
                SqliteAuditSchemaScripts.CreateTargetOptions(options, options.TableName),
                SqliteAuditSchemaScripts.RecordsDefinition,
                cancellationToken)
            .ConfigureAwait(false);

        await SqliteSchemaManager.EnsureAsync(
                connectionFactory,
                SqliteAuditSchemaScripts.CreateTargetOptions(options, options.HeadsTableName),
                SqliteAuditSchemaScripts.HeadsDefinition,
                cancellationToken)
            .ConfigureAwait(false);

        await SqliteSchemaManager.EnsureAsync(
                connectionFactory,
                SqliteAuditSchemaScripts.CreateTargetOptions(options, options.CheckpointsTableName),
                SqliteAuditSchemaScripts.CheckpointsDefinition,
                cancellationToken)
            .ConfigureAwait(false);

        if (options.EnableAppendOnlyTriggers)
        {
            var logger = options.Logger ?? NullSqliteSchemaLogger.Instance;
            var triggerSql = SqliteAuditSchemaScripts.BuildAppendOnlyTriggersScript(options);

            await connectionFactory.ExecuteWriteAsync(
                    (connection, transaction, ct) =>
                        SqliteSchemaExecutor.ExecuteScriptAsync(connection, transaction, triggerSql, logger, ct),
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Validates that the audit tables (and optional append-only triggers) match
    ///     <see cref="CurrentSchemaVersion" />.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The table and metadata options.</param>
    /// <param name="cancellationToken">A token used to cancel validation.</param>
    /// <returns>A task that completes when validation succeeds.</returns>
    /// <exception cref="SqliteSchemaDriftException">
    ///     Thrown when a table or trigger is missing, incomplete, or recorded at an unexpected schema version.
    /// </exception>
    public static async Task ValidateAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteAuditStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteAuditStoreOptions();
        options.Validate();

        await SqliteSchemaManager.ValidateAsync(
                connectionFactory,
                SqliteAuditSchemaScripts.CreateTargetOptions(options, options.TableName),
                SqliteAuditSchemaScripts.RecordsDefinition,
                cancellationToken)
            .ConfigureAwait(false);

        await SqliteSchemaManager.ValidateAsync(
                connectionFactory,
                SqliteAuditSchemaScripts.CreateTargetOptions(options, options.HeadsTableName),
                SqliteAuditSchemaScripts.HeadsDefinition,
                cancellationToken)
            .ConfigureAwait(false);

        await SqliteSchemaManager.ValidateAsync(
                connectionFactory,
                SqliteAuditSchemaScripts.CreateTargetOptions(options, options.CheckpointsTableName),
                SqliteAuditSchemaScripts.CheckpointsDefinition,
                cancellationToken)
            .ConfigureAwait(false);

        if (options.EnableAppendOnlyTriggers)
        {
            await ValidateAppendOnlyTriggersAsync(connectionFactory, options, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Verifies that the configured append-only triggers exist on the audit records table.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The audit store options.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns>A task that completes when both triggers exist.</returns>
    private static async Task ValidateAppendOnlyTriggersAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteAuditStoreOptions options,
        CancellationToken cancellationToken)
    {
        var logger = options.Logger ?? NullSqliteSchemaLogger.Instance;
        var lease = await connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (lease.ConfigureAwait(false))
        {
            List<string> missingTriggers = [];

            foreach (var triggerName in SqliteAuditSchemaScripts.GetRequiredTriggerNames(options))
            {
                using var command = lease.Connection.CreateCommand();
                command.CommandText = """
                                      SELECT EXISTS (
                                          SELECT 1
                                          FROM sqlite_master
                                          WHERE type = 'trigger'
                                            AND tbl_name = @tableName
                                            AND name = @triggerName
                                      );
                                      """;
                command.Parameters.AddWithValue("@tableName", options.TableName);
                command.Parameters.AddWithValue("@triggerName", triggerName);

                var exists = Convert.ToInt64(
                    await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false),
                    CultureInfo.InvariantCulture) != 0;

                if (!exists)
                {
                    missingTriggers.Add(triggerName);
                }
            }

            if (missingTriggers.Count > 0)
            {
                var exception = new SqliteSchemaDriftException(
                    ComponentName,
                    options.TableName,
                    CurrentSchemaVersion,
                    null,
                    $"Missing append-only triggers: {string.Join(", ", missingTriggers)}.");

                logger.Log(SqliteSchemaLogLevel.Error, exception.Message, exception);
                throw exception;
            }
        }
    }
}
