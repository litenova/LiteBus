using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Creates, upgrades, and validates LiteBus SQLite store schemas at each component's current version.
/// </summary>
internal static class SqliteSchemaManager
{
    /// <summary>
    ///     Creates or upgrades one LiteBus SQLite store schema inside a <c>BEGIN IMMEDIATE</c> transaction.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The store table and metadata options.</param>
    /// <param name="definition">The component schema definition.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when the schema reaches the expected version.</returns>
    internal static async Task EnsureAsync(
        SqliteConnectionFactory connectionFactory,
        ISqliteStoreTableOptions options,
        SqliteComponentSchemaDefinition definition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(definition);

        var logger = options.Logger ?? NullSqliteSchemaLogger.Instance;

        logger.Log(
            SqliteSchemaLogLevel.Information,
            $"Ensuring {definition.Component} schema creation for '{options.TableName}'.");

        await connectionFactory.ExecuteWriteAsync(
            async (connection, transaction, ct) =>
            {
                var context = SqliteSchemaOperationContext.ForComponent(
                    connection,
                    transaction,
                    options,
                    definition,
                    logger);

                await ApplyEnsureAsync(context, ct).ConfigureAwait(false);
            },
            cancellationToken).ConfigureAwait(false);

        logger.Log(
            SqliteSchemaLogLevel.Information,
            $"Schema creation complete for {definition.Component} table '{options.TableName}'.");
    }

    /// <summary>
    ///     Validates that one LiteBus SQLite store schema matches the current package version.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The store table and metadata options.</param>
    /// <param name="definition">The component schema definition.</param>
    /// <param name="cancellationToken">A token used to cancel validation.</param>
    /// <returns>A task that completes when validation succeeds.</returns>
    internal static async Task ValidateAsync(
        SqliteConnectionFactory connectionFactory,
        ISqliteStoreTableOptions options,
        SqliteComponentSchemaDefinition definition,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(definition);

        var logger = options.Logger ?? NullSqliteSchemaLogger.Instance;

        logger.Log(
            SqliteSchemaLogLevel.Debug,
            $"Validating {definition.Component} schema for '{options.TableName}'.");

        var lease = await connectionFactory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (lease.ConfigureAwait(false))
        {
            var context = SqliteSchemaOperationContext.ForComponent(
                lease.Connection,
                null,
                options,
                definition,
                logger);

            await ValidateCoreAsync(context, cancellationToken).ConfigureAwait(false);
        }

        logger.Log(
            SqliteSchemaLogLevel.Information,
            $"Schema validation succeeded for {definition.Component} table '{options.TableName}'.");
    }

    /// <summary>
    ///     Creates the schema when missing, applies pending upgrades, ensures indexes, and records version metadata.
    /// </summary>
    /// <param name="context">The schema operation context.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when bootstrap finishes.</returns>
    private static async Task ApplyEnsureAsync(
        SqliteSchemaOperationContext context,
        CancellationToken cancellationToken)
    {
        var definition = context.Definition ?? throw new InvalidOperationException("Schema ensure requires a component schema definition.");

        await SqliteSchemaVersionStore.EnsureMetadataTableAsync(context, cancellationToken).ConfigureAwait(false);

        var tableExists = await SqliteSchemaInspector.TableExistsAsync(
                context.Connection,
                context.Transaction,
                context.StoreTable,
                cancellationToken)
            .ConfigureAwait(false);

        if (!tableExists)
        {
            context.Logger.Log(
                SqliteSchemaLogLevel.Information,
                $"Creating {definition.Component} schema version {definition.CurrentSchemaVersion} for '{context.StoreTable.TableName}'.");

            await SqliteSchemaExecutor.ExecuteScriptAsync(
                    context.Connection,
                    context.Transaction,
                    definition.BuildBaselineCreateScript(context.Options),
                    context.Logger,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var columns = await SqliteSchemaInspector.GetColumnNamesAsync(
                context.Connection,
                context.Transaction,
                context.StoreTable,
                cancellationToken)
            .ConfigureAwait(false);

        var inferredVersion = SqliteSchemaInspector.InferVersionFromColumns(columns, definition.VersionColumnSets);

        if (inferredVersion < definition.CurrentSchemaVersion &&
            inferredVersion >= 1 &&
            TryGetUpgradePath(definition, inferredVersion, out var upgradeScripts))
        {
            await ApplyUpgradeScriptsAsync(context, upgradeScripts, cancellationToken).ConfigureAwait(false);

            columns = await SqliteSchemaInspector.GetColumnNamesAsync(
                    context.Connection,
                    context.Transaction,
                    context.StoreTable,
                    cancellationToken)
                .ConfigureAwait(false);

            inferredVersion = SqliteSchemaInspector.InferVersionFromColumns(columns, definition.VersionColumnSets);
        }

        if (inferredVersion < definition.CurrentSchemaVersion)
        {
            string details = tableExists && definition.CurrentSchemaVersion == 1
                ? "The existing table does not match the current LiteBus schema version 1 column set."
                : $"Table column set infers schema version {inferredVersion}.";

            var exception = new SqliteSchemaDriftException(
                definition.Component,
                context.StoreTable.TableName,
                definition.CurrentSchemaVersion,
                inferredVersion > 0 ? inferredVersion : null,
                details);

            context.Logger.Log(SqliteSchemaLogLevel.Error, exception.Message, exception);
            throw exception;
        }

        await ValidateRequiredColumnDataTypesAsync(context, cancellationToken).ConfigureAwait(false);

        await SqliteSchemaExecutor.ExecuteScriptAsync(
                context.Connection,
                context.Transaction,
                definition.BuildEnsureIndexesScript(context.Options),
                context.Logger,
                cancellationToken)
            .ConfigureAwait(false);

        await SqliteSchemaVersionStore.SetVersionAsync(
                context,
                definition.CurrentSchemaVersion,
                DateTimeOffset.UtcNow,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Runs pending upgrade scripts that bring an older table to the current schema version.
    /// </summary>
    /// <param name="context">The schema operation context.</param>
    /// <param name="upgradeScripts">The ordered upgrade scripts.</param>
    /// <param name="cancellationToken">A token used to cancel execution.</param>
    /// <returns>A task that completes when every upgrade script has run.</returns>
    private static async Task ApplyUpgradeScriptsAsync(
        SqliteSchemaOperationContext context,
        IReadOnlyList<SqliteSchemaUpgradeScript> upgradeScripts,
        CancellationToken cancellationToken)
    {
        var definition = context.Definition ?? throw new InvalidOperationException("Schema upgrade requires a component schema definition.");

        foreach (var upgradeScript in upgradeScripts)
        {
            context.Logger.Log(
                SqliteSchemaLogLevel.Information,
                $"Upgrading {definition.Component} schema from version {upgradeScript.TargetVersion - 1} to version " +
                $"{upgradeScript.TargetVersion} for '{context.StoreTable.TableName}'.");

            await SqliteSchemaExecutor.ExecuteScriptAsync(
                    context.Connection,
                    context.Transaction,
                    upgradeScript.BuildScript(context.Options),
                    context.Logger,
                    cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Validates table shape and recorded schema version against the current package release.
    /// </summary>
    /// <param name="context">The schema operation context.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns>A task that completes when validation succeeds.</returns>
    private static async Task ValidateCoreAsync(
        SqliteSchemaOperationContext context,
        CancellationToken cancellationToken)
    {
        var definition = context.Definition ?? throw new InvalidOperationException("Schema validation requires a component schema definition.");

        var tableExists = await SqliteSchemaInspector.TableExistsAsync(
                context.Connection,
                context.Transaction,
                context.StoreTable,
                cancellationToken)
            .ConfigureAwait(false);

        if (!tableExists)
        {
            var exception = new SqliteSchemaDriftException(
                definition.Component,
                context.StoreTable.TableName,
                definition.CurrentSchemaVersion,
                null,
                $"Table '{context.StoreTable.TableName}' does not exist.");

            context.Logger.Log(SqliteSchemaLogLevel.Error, exception.Message, exception);
            throw exception;
        }

        var columns = await SqliteSchemaInspector.GetColumnNamesAsync(
                context.Connection,
                context.Transaction,
                context.StoreTable,
                cancellationToken)
            .ConfigureAwait(false);

        SqliteSchemaInspector.ValidateRequiredColumns(
            columns,
            SqliteSchemaInspector.GetRequiredColumns(definition.VersionColumnSets, definition.CurrentSchemaVersion),
            out var missingColumns);

        if (missingColumns.Count > 0)
        {
            var inferredVersion = SqliteSchemaInspector.InferVersionFromColumns(columns, definition.VersionColumnSets);
            var exception = new SqliteSchemaDriftException(
                definition.Component,
                context.StoreTable.TableName,
                definition.CurrentSchemaVersion,
                inferredVersion > 0 ? inferredVersion : null,
                $"Missing columns: {string.Join(", ", missingColumns)}.");

            context.Logger.Log(SqliteSchemaLogLevel.Error, exception.Message, exception);
            throw exception;
        }

        await ValidateRequiredColumnDataTypesAsync(context, cancellationToken).ConfigureAwait(false);

        var recordedVersion = await SqliteSchemaVersionStore.GetVersionAsync(context, cancellationToken)
            .ConfigureAwait(false);

        if (recordedVersion != 0 && recordedVersion != definition.CurrentSchemaVersion)
        {
            var exception = new SqliteSchemaDriftException(
                definition.Component,
                context.StoreTable.TableName,
                definition.CurrentSchemaVersion,
                recordedVersion,
                "The recorded schema version does not match the current LiteBus schema contract.");

            context.Logger.Log(SqliteSchemaLogLevel.Error, exception.Message, exception);
            throw exception;
        }

        if (ShouldValidateIndexes(context.Options))
        {
            await ValidateRequiredIndexesAsync(context, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Returns the ordered upgrade scripts from <paramref name="fromVersion" /> to the current schema version.
    /// </summary>
    /// <param name="definition">The component schema definition.</param>
    /// <param name="fromVersion">The existing version.</param>
    /// <param name="upgradeScripts">The ordered upgrade scripts when a complete path exists.</param>
    /// <returns><see langword="true" /> when a full path exists; otherwise <see langword="false" />.</returns>
    private static bool TryGetUpgradePath(
        SqliteComponentSchemaDefinition definition,
        int fromVersion,
        out IReadOnlyList<SqliteSchemaUpgradeScript> upgradeScripts)
    {
        List<SqliteSchemaUpgradeScript> path = [];

        for (var targetVersion = fromVersion + 1; targetVersion <= definition.CurrentSchemaVersion; targetVersion++)
        {
            var found = false;

            foreach (var candidate in definition.UpgradeScripts)
            {
                if (candidate.TargetVersion == targetVersion)
                {
                    path.Add(candidate);
                    found = true;
                    break;
                }
            }

            if (!found)
            {
                upgradeScripts = [];
                return false;
            }
        }

        upgradeScripts = path;
        return true;
    }

    /// <summary>
    ///     Returns <see langword="true" /> when startup validation should verify required indexes on the store table.
    /// </summary>
    /// <param name="options">The store table options.</param>
    /// <returns><see langword="true" /> when index validation is enabled; otherwise <see langword="false" />.</returns>
    private static bool ShouldValidateIndexes(ISqliteStoreTableOptions options)
    {
        return options is not SqliteSchemaStoreOptions storeOptions || storeOptions.ValidateIndexesOnStartup;
    }

    /// <summary>
    ///     Validates that all required indexes for the current schema version exist on the store table.
    /// </summary>
    /// <param name="context">The schema operation context.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns>A task that completes when validation succeeds.</returns>
    private static async Task ValidateRequiredIndexesAsync(
        SqliteSchemaOperationContext context,
        CancellationToken cancellationToken)
    {
        var definition = context.Definition ?? throw new InvalidOperationException("Index validation requires a component schema definition.");
        List<string> missingIndexes = [];

        foreach (var indexName in definition.GetRequiredIndexNames(context.Options))
        {
            if (!await SqliteSchemaInspector.IndexExistsAsync(
                        context.Connection,
                        context.Transaction,
                        context.StoreTable,
                        indexName,
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                missingIndexes.Add(indexName);
            }
        }

        if (missingIndexes.Count == 0)
        {
            return;
        }

        var exception = new SqliteSchemaDriftException(
            definition.Component,
            context.StoreTable.TableName,
            definition.CurrentSchemaVersion,
            null,
            $"Missing indexes: {string.Join(", ", missingIndexes)}.");

        context.Logger.Log(SqliteSchemaLogLevel.Error, exception.Message, exception);
        throw exception;
    }

    /// <summary>
    ///     Validates column types that are part of the current component schema contract.
    /// </summary>
    /// <param name="context">The schema operation context.</param>
    /// <param name="cancellationToken">A token used to cancel the lookup.</param>
    /// <returns>A task that completes when all required column types match.</returns>
    private static async Task ValidateRequiredColumnDataTypesAsync(
        SqliteSchemaOperationContext context,
        CancellationToken cancellationToken)
    {
        var definition = context.Definition ?? throw new InvalidOperationException("Column type validation requires a component schema definition.");
        var actualDataTypes = await SqliteSchemaInspector.GetColumnDataTypesAsync(
                context.Connection,
                context.Transaction,
                context.StoreTable,
                cancellationToken)
            .ConfigureAwait(false);
        var mismatches = SqliteSchemaInspector.GetColumnDataTypeMismatches(
            actualDataTypes,
            definition.RequiredColumnDataTypes);

        if (mismatches.Count == 0)
        {
            return;
        }

        var exception = new SqliteSchemaDriftException(
            definition.Component,
            context.StoreTable.TableName,
            definition.CurrentSchemaVersion,
            null,
            $"Column type mismatches: {string.Join(", ", mismatches)}.");

        context.Logger.Log(SqliteSchemaLogLevel.Error, exception.Message, exception);
        throw exception;
    }
}
