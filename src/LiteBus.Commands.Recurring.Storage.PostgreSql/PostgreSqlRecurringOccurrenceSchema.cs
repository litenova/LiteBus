using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.PostgreSql;
using Npgsql;

namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Creates and validates the PostgreSQL recurring occurrence schema used by <see cref="PostgreSqlRecurringOccurrenceStore" />.
/// </summary>
/// <remarks>
///     Schema ownership has three forms. Call <see cref="GetCreateScript(PostgreSqlRecurringLeaseOptions?)" /> or copy
///     the files in <see cref="SqlFiles" /> in a migration pipeline. Call
///     <see cref="EnsureAsync(NpgsqlDataSource, PostgreSqlRecurringLeaseOptions?, CancellationToken)" /> at startup or in
///     a deploy job. Or set <see cref="PostgreSqlRecurringLeaseOptions.EnsureSchemaCreationOnStartup" /> to
///     <see langword="true" /> and register the module so the schema initializer runs at host startup. The occurrences
///     table is schema version 2 beside the leases table at version 1. Each row records one scheduled occurrence keyed
///     by its stable occurrence key, so a restarting loop can decide whether one catch-up pass is still due.
/// </remarks>
public static class PostgreSqlRecurringOccurrenceSchema
{
    /// <summary>
    ///     Schema version of the occurrences table in this package release.
    /// </summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>
    ///     Component name recorded in the schema metadata table.
    /// </summary>
    public const string ComponentName = "recurring";

    /// <summary>
    ///     Gets the canonical occurrence SQL files shipped with the recurring PostgreSQL package.
    /// </summary>
    /// <remarks>
    ///     Paths are relative to the repository root, for example
    ///     <c>src/LiteBus.Commands.Recurring.Storage.PostgreSql/Sql/recurring/v2/create.sql</c>. Replace
    ///     <c>{{TokenName}}</c> placeholders with quoted identifiers for your schema and table names before running the
    ///     scripts manually, or call <see cref="GetCreateScript(PostgreSqlRecurringLeaseOptions?)" /> to render them.
    /// </remarks>
    public static IReadOnlyList<PostgreSqlSchemaSqlFile> SqlFiles => PostgreSqlRecurringOccurrenceSchemaScripts.SqlFiles;

    /// <summary>
    ///     Returns the SQL script that creates the current recurring occurrences table, indexes, and metadata table.
    /// </summary>
    /// <param name="options">The schema and table options. Defaults create <c>public.litebus_recurring_occurrences</c>.</param>
    /// <returns>The canonical create script for <see cref="CurrentSchemaVersion" />.</returns>
    public static string GetCreateScript(PostgreSqlRecurringLeaseOptions? options = null)
    {
        options ??= new PostgreSqlRecurringLeaseOptions();

        return PostgreSqlRecurringOccurrenceSchemaScripts.BuildCreateScript(new OccurrenceTableOptions(options));
    }

    /// <summary>
    ///     Creates the recurring occurrence schema when required.
    /// </summary>
    /// <param name="dataSource">The data source the schema statements run on.</param>
    /// <param name="options">The schema and occurrence table options.</param>
    /// <param name="cancellationToken">Cancels creation before the schema reaches the expected version.</param>
    /// <returns>A task that completes when the schema reaches the expected version.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     The operation is idempotent and safe to run from multiple application instances. One instance acquires a
    ///     PostgreSQL advisory lock while creating the schema; the others wait until the schema reaches the expected version.
    /// </remarks>
    public static Task EnsureAsync(
        NpgsqlDataSource dataSource,
        PostgreSqlRecurringLeaseOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        options ??= new PostgreSqlRecurringLeaseOptions();

        return PostgreSqlSchemaManager.EnsureAsync(
            dataSource,
            new OccurrenceTableOptions(options),
            PostgreSqlRecurringOccurrenceSchemaScripts.Definition,
            cancellationToken);
    }

    /// <summary>
    ///     Validates that the recurring occurrences table matches <see cref="CurrentSchemaVersion" />.
    /// </summary>
    /// <param name="dataSource">The data source the schema statements run on.</param>
    /// <param name="options">The schema and occurrence table options.</param>
    /// <param name="cancellationToken">Cancels validation before completion.</param>
    /// <returns>A task that completes when validation succeeds.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    /// <exception cref="PostgreSqlSchemaDriftException">
    ///     Thrown when the table is missing, incomplete, or recorded at an unexpected schema version.
    /// </exception>
    public static Task ValidateAsync(
        NpgsqlDataSource dataSource,
        PostgreSqlRecurringLeaseOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dataSource);

        options ??= new PostgreSqlRecurringLeaseOptions();

        return PostgreSqlSchemaManager.ValidateAsync(
            dataSource,
            new OccurrenceTableOptions(options),
            PostgreSqlRecurringOccurrenceSchemaScripts.Definition,
            cancellationToken);
    }

    /// <summary>
    ///     Presents the occurrences table of <see cref="PostgreSqlRecurringLeaseOptions" /> as the store table the shared
    ///     schema helpers bootstrap.
    /// </summary>
    /// <remarks>
    ///     The shared schema manager bootstraps one table per definition and reads that table from
    ///     <see cref="IPostgreSqlStoreTableOptions.TableName" />, which names the leases table on the module options.
    ///     This adapter repoints the store table at <see cref="PostgreSqlRecurringLeaseOptions.OccurrenceTableName" />
    ///     while keeping the schema, metadata, logging, and index-validation settings, so occurrence bootstrap reuses the
    ///     same advisory locking, idempotent scripts, and drift errors as the leases table.
    /// </remarks>
    private sealed record OccurrenceTableOptions : PostgreSqlSchemaStoreOptions, IPostgreSqlStoreTableOptions
    {
        /// <summary>
        ///     Creates the adapter that presents the occurrence table as the store table.
        /// </summary>
        /// <param name="options">The module options that supply the schema, occurrence table, and metadata names.</param>
        /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
        public OccurrenceTableOptions(PostgreSqlRecurringLeaseOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            SchemaName = options.SchemaName;
            TableName = options.OccurrenceTableName;
            MetadataSchemaName = options.MetadataSchemaName;
            MetadataTableName = options.MetadataTableName;
            Logger = options.Logger;
            ValidateIndexesOnStartup = options.ValidateIndexesOnStartup;
        }

        /// <summary>
        ///     Gets the PostgreSQL schema that contains the recurring occurrences table.
        /// </summary>
        public string SchemaName { get; }

        /// <summary>
        ///     Gets the recurring occurrences table name.
        /// </summary>
        public string TableName { get; }
    }
}
