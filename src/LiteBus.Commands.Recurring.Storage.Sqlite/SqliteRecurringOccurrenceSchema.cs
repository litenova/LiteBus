using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Creates and validates the SQLite recurring occurrence schema used by
///     <see cref="SqliteRecurringOccurrenceStore" />.
/// </summary>
public static class SqliteRecurringOccurrenceSchema
{
    /// <summary>
    ///     Gets the recurring occurrences table schema version implemented by this package release.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    ///     Gets the component name recorded in the schema version metadata table.
    /// </summary>
    public const string ComponentName = SqliteSchemaComponents.RecurringOccurrences;

    /// <summary>
    ///     Gets the canonical occurrence SQL files shipped with the recurring SQLite package.
    /// </summary>
    public static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles => SqliteRecurringOccurrenceSchemaScripts.SqlFiles;

    /// <summary>
    ///     Returns the SQL script that creates the current recurring occurrences table, indexes, and metadata table.
    /// </summary>
    /// <param name="options">The schema and table options. Defaults create <c>litebus_recurring_occurrences</c>.</param>
    /// <returns>The canonical create script for <see cref="CurrentSchemaVersion" />.</returns>
    /// <exception cref="ArgumentException">
    ///     The table names in <paramref name="options" /> are <see langword="null" />, empty, or whitespace.
    /// </exception>
    public static string GetCreateScript(SqliteRecurringLeaseOptions? options = null)
    {
        options ??= new SqliteRecurringLeaseOptions();
        options.Validate();

        return SqliteRecurringOccurrenceSchemaScripts.BuildCreateScript(new OccurrenceTableOptions(options));
    }

    /// <summary>
    ///     Ensures the recurring occurrence schema exists at <see cref="CurrentSchemaVersion" />.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The schema and table options.</param>
    /// <param name="cancellationToken">Cancels schema creation before it completes.</param>
    /// <returns>A task that completes when the schema reaches the expected version.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">
    ///     The table names in <paramref name="options" /> are <see langword="null" />, empty, or whitespace.
    /// </exception>
    public static Task EnsureAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteRecurringLeaseOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteRecurringLeaseOptions();
        options.Validate();

        return SqliteSchemaManager.EnsureAsync(
            connectionFactory,
            new OccurrenceTableOptions(options),
            SqliteRecurringOccurrenceSchemaScripts.Definition,
            cancellationToken);
    }

    /// <summary>
    ///     Validates that the recurring occurrences table matches <see cref="CurrentSchemaVersion" />.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The schema and table options.</param>
    /// <param name="cancellationToken">Cancels schema validation before it completes.</param>
    /// <returns>A task that completes when validation succeeds.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">
    ///     The table names in <paramref name="options" /> are <see langword="null" />, empty, or whitespace.
    /// </exception>
    /// <exception cref="SqliteSchemaDriftException">
    ///     The occurrences table is missing, incomplete, or recorded at an unexpected schema version.
    /// </exception>
    public static Task ValidateAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteRecurringLeaseOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteRecurringLeaseOptions();
        options.Validate();

        return SqliteSchemaManager.ValidateAsync(
            connectionFactory,
            new OccurrenceTableOptions(options),
            SqliteRecurringOccurrenceSchemaScripts.Definition,
            cancellationToken);
    }

    /// <summary>
    ///     Presents the occurrences table of <see cref="SqliteRecurringLeaseOptions" /> as the store table the shared
    ///     schema helpers bootstrap.
    /// </summary>
    private sealed record OccurrenceTableOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions
    {
        /// <summary>
        ///     Creates table options that present the occurrence table from <paramref name="options" /> to the shared
        ///     schema helpers.
        /// </summary>
        /// <param name="options">The module options supplying the occurrence table and metadata settings.</param>
        /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
        public OccurrenceTableOptions(SqliteRecurringLeaseOptions options)
        {
            ArgumentNullException.ThrowIfNull(options);

            TableName = options.OccurrenceTableName;
            MetadataTableName = options.MetadataTableName;
            Logger = options.Logger;
            ValidateIndexesOnStartup = options.ValidateIndexesOnStartup;
        }

        /// <summary>
        ///     Gets the recurring occurrences table name.
        /// </summary>
        public string TableName { get; }
    }
}
