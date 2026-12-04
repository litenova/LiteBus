using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Creates and validates the SQLite outbox schema used by <see cref="SqliteOutboxStore" />.
/// </summary>
/// <remarks>
///     <para>
///         LiteBus supports three schema ownership models:
///     </para>
///     <list type="number">
///         <item>
///             <description>
///                 <strong>Migration-owned (recommended for production).</strong> Copy the SQL files listed in
///                 <see cref="SqlFiles" /> or call <see cref="GetCreateScript(SqliteOutboxStoreOptions?)" /> in your
///                 migration pipeline.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Explicit bootstrap.</strong> Call
///                 <see cref="EnsureAsync(SqliteConnectionFactory, SqliteOutboxStoreOptions?, CancellationToken)" />
///                 during application startup or a deploy job.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Opt-in host bootstrap.</strong> Set
///                 <see cref="SqliteOutboxStoreOptions.EnsureSchemaCreationOnStartup" /> to <see langword="true" /> and
///                 register the SQLite outbox storage module.
///             </description>
///         </item>
///     </list>
/// </remarks>
public static class SqliteOutboxSchema
{
    /// <summary>
    ///     Gets the outbox table schema version implemented by this package release.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    ///     Gets the canonical SQL files shipped with the outbox SQLite package.
    /// </summary>
    public static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles => SqliteOutboxSchemaScripts.SqlFiles;

    /// <summary>
    ///     Returns the SQL script that creates the current outbox table, indexes, and metadata table.
    /// </summary>
    /// <param name="options">The table and metadata options. Defaults create <c>litebus_outbox_messages</c>.</param>
    /// <returns>The canonical create script for <see cref="CurrentSchemaVersion" />.</returns>
    public static string GetCreateScript(SqliteOutboxStoreOptions? options = null)
    {
        options ??= new SqliteOutboxStoreOptions();
        return SqliteOutboxSchemaScripts.BuildCreateScript(options);
    }

    /// <summary>
    ///     Creates the outbox schema when required.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The table and metadata options.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when the schema reaches the expected version.</returns>
    public static Task EnsureAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteOutboxStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteOutboxStoreOptions();

        return SqliteSchemaManager.EnsureAsync(
            connectionFactory,
            options,
            SqliteOutboxSchemaScripts.Definition,
            cancellationToken);
    }

    /// <summary>
    ///     Validates that the outbox table matches <see cref="CurrentSchemaVersion" />.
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
        SqliteOutboxStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteOutboxStoreOptions();

        return SqliteSchemaManager.ValidateAsync(
            connectionFactory,
            options,
            SqliteOutboxSchemaScripts.Definition,
            cancellationToken);
    }
}
