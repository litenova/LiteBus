using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Creates and validates the SQLite saga schema used by <see cref="SqliteSagaStore" />.
/// </summary>
/// <remarks>
///     <para>
///         LiteBus supports three schema ownership models:
///     </para>
///     <list type="number">
///         <item>
///             <description>
///                 <strong>Migration-owned (recommended for production).</strong> Copy the SQL files listed in
///                 <see cref="SqlFiles" /> or call <see cref="GetCreateScript(SqliteSagaStoreOptions?)" /> in your
///                 migration pipeline.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Explicit bootstrap.</strong> Call
///                 <see cref="EnsureAsync(SqliteConnectionFactory, SqliteSagaStoreOptions?, CancellationToken)" />
///                 during application startup or a deploy job.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Opt-in host bootstrap.</strong> Set
///                 <see cref="SqliteSagaStoreOptions.EnsureSchemaCreationOnStartup" /> to <see langword="true" /> and
///                 register the SQLite saga module.
///             </description>
///         </item>
///     </list>
///     <para>
///         The saga schema uses version 2. Its create script includes the applied message identifier used for
///         duplicate dispatch suppression and the lifecycle state columns used to query held or waiting sagas.
///     </para>
/// </remarks>
public static class SqliteSagaSchema
{
    /// <summary>
    ///     Gets the saga table schema version implemented by this package release.
    /// </summary>
    public const int CurrentSchemaVersion = 2;

    /// <summary>
    ///     Gets the canonical SQL files shipped with the saga SQLite package.
    /// </summary>
    /// <remarks>
    ///     Paths are relative to the repository root, for example
    ///     <c>src/LiteBus.Saga.Storage.Sqlite/Sql/saga/v1/create.sql</c>. Replace
    ///     <c>{{TokenName}}</c> placeholders with quoted identifiers for your table name before running the
    ///     scripts manually, or call <see cref="GetCreateScript(SqliteSagaStoreOptions?)" /> to render them.
    /// </remarks>
    public static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles => SqliteSagaSchemaScripts.SqlFiles;

    /// <summary>
    ///     Returns the SQL script that creates the current saga table, indexes, and metadata table.
    /// </summary>
    /// <param name="options">The table and metadata options. Defaults create <c>litebus_sagas</c>.</param>
    /// <returns>The canonical create script for <see cref="CurrentSchemaVersion" />.</returns>
    public static string GetCreateScript(SqliteSagaStoreOptions? options = null)
    {
        return SqliteSagaSchemaScripts.GetCreateScript(options);
    }

    /// <summary>
    ///     Creates the saga schema when required.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The table and metadata options.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when the schema reaches the expected version.</returns>
    public static Task EnsureAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteSagaStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteSagaStoreOptions();

        return SqliteSchemaManager.EnsureAsync(
            connectionFactory,
            options,
            SqliteSagaSchemaScripts.Definition,
            cancellationToken);
    }

    /// <summary>
    ///     Validates that the saga table matches <see cref="CurrentSchemaVersion" />.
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
        SqliteSagaStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteSagaStoreOptions();

        return SqliteSchemaManager.ValidateAsync(
            connectionFactory,
            options,
            SqliteSagaSchemaScripts.Definition,
            cancellationToken);
    }
}
