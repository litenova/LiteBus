using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Creates and validates the SQLite recurring lease schema used by <see cref="SqliteRecurringCommandLease" />.
/// </summary>
public static class SqliteRecurringLeaseSchema
{
    /// <summary>
    ///     Gets the recurring leases table schema version implemented by this package release.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    ///     Gets the component name recorded in the schema version metadata table.
    /// </summary>
    public const string ComponentName = SqliteSchemaComponents.RecurringLeases;

    /// <summary>
    ///     Gets the canonical SQL files shipped with the recurring SQLite package.
    /// </summary>
    public static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles => SqliteRecurringLeaseSchemaScripts.SqlFiles;

    /// <summary>
    ///     Returns the SQL script that creates the current recurring leases table, indexes, and metadata table.
    /// </summary>
    /// <param name="options">The schema and table options. Defaults create <c>litebus_recurring_leases</c>.</param>
    /// <returns>The canonical create script for <see cref="CurrentSchemaVersion" />.</returns>
    /// <exception cref="ArgumentException">
    ///     The table names in <paramref name="options" /> are <see langword="null" />, empty, or whitespace.
    /// </exception>
    public static string GetCreateScript(SqliteRecurringLeaseOptions? options = null)
    {
        options ??= new SqliteRecurringLeaseOptions();
        options.Validate();

        return SqliteRecurringLeaseSchemaScripts.GetCreateScript(options);
    }

    /// <summary>
    ///     Creates the recurring lease schema when required.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The schema and table options.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when the schema reaches the expected version.</returns>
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
            options,
            SqliteRecurringLeaseSchemaScripts.Definition,
            cancellationToken);
    }

    /// <summary>
    ///     Validates that the recurring leases table matches <see cref="CurrentSchemaVersion" />.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The schema and table options.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when validation succeeds.</returns>
    /// <exception cref="ArgumentException">
    ///     The table names in <paramref name="options" /> are <see langword="null" />, empty, or whitespace.
    /// </exception>
    /// <exception cref="SqliteSchemaDriftException">
    ///     Thrown when the table is missing, incomplete, or recorded at an unexpected schema version.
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
            options,
            SqliteRecurringLeaseSchemaScripts.Definition,
            cancellationToken);
    }
}
