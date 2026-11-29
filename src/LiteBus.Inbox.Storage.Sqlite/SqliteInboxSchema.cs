using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Creates and validates the SQLite inbox schema used by <see cref="SqliteInboxStore" />.
/// </summary>
/// <remarks>
///     <para>
///         LiteBus supports three schema ownership models:
///     </para>
///     <list type="number">
///         <item>
///             <description>
///                 <strong>Migration-owned (recommended for production).</strong> Copy the SQL files listed in
///                 <see cref="SqlFiles" /> or call <see cref="GetCreateScript(SqliteInboxStoreOptions?)" /> in your
///                 migration pipeline.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Explicit bootstrap.</strong> Call
///                 <see cref="EnsureAsync(SqliteConnectionFactory, SqliteInboxStoreOptions?, CancellationToken)" />
///                 during application startup or a deploy job.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Opt-in host bootstrap.</strong> Set
///                 <see cref="SqliteInboxStoreOptions.EnsureSchemaCreationOnStartup" /> to <see langword="true" /> and
///                 register the SQLite inbox storage module.
///             </description>
///         </item>
///     </list>
///     <para>
///         Physical table schema version is tracked separately from message contract version stored on each row.
///         Contract version describes payload shape; table schema version describes columns and indexes managed by
///         LiteBus.
///     </para>
/// </remarks>
public static class SqliteInboxSchema
{
    /// <summary>
    ///     Gets the inbox table schema version implemented by this package release.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    ///     Gets the canonical SQL files shipped with the inbox SQLite package.
    /// </summary>
    public static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles => SqliteInboxSchemaScripts.SqlFiles;

    /// <summary>
    ///     Returns the SQL script that creates the current inbox table, indexes, and metadata table.
    /// </summary>
    /// <param name="options">The table and metadata options. Defaults create <c>litebus_inbox_messages</c>.</param>
    /// <returns>The canonical create script for <see cref="CurrentSchemaVersion" />.</returns>
    public static string GetCreateScript(SqliteInboxStoreOptions? options = null)
    {
        options ??= new SqliteInboxStoreOptions();
        return SqliteInboxSchemaScripts.BuildCreateScript(options);
    }

    /// <summary>
    ///     Creates the inbox schema when required.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The table and metadata options.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when the schema reaches the expected version.</returns>
    public static Task EnsureAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteInboxStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteInboxStoreOptions();

        return SqliteSchemaManager.EnsureAsync(
            connectionFactory,
            options,
            SqliteInboxSchemaScripts.Definition,
            cancellationToken);
    }

    /// <summary>
    ///     Validates that the inbox table matches <see cref="CurrentSchemaVersion" />.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The table and metadata options.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when validation succeeds.</returns>
    /// <exception cref="SqliteSchemaDriftException">
    ///     Thrown when the table is missing, incomplete, or recorded at an unexpected schema version.
    /// </exception>
    public static Task ValidateAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteInboxStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteInboxStoreOptions();

        return SqliteSchemaManager.ValidateAsync(
            connectionFactory,
            options,
            SqliteInboxSchemaScripts.Definition,
            cancellationToken);
    }
}
