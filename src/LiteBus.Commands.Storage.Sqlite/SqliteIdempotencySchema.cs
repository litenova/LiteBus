using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Creates and validates the SQLite idempotency schema used by <see cref="SqliteIdempotencyStore" /> and
///     <see cref="SqliteTransactionalIdempotencyStore" />.
/// </summary>
/// <remarks>
///     <para>
///         LiteBus supports three schema ownership models:
///     </para>
///     <list type="number">
///         <item>
///             <description>
///                 <strong>Migration-owned (recommended for production).</strong> Copy the SQL files listed in
///                 <see cref="SqlFiles" /> or call <see cref="GetCreateScript(SqliteIdempotencyStoreOptions?)" /> in your
///                 migration pipeline.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Explicit bootstrap.</strong> Call
///                 <see cref="EnsureAsync(SqliteConnectionFactory, SqliteIdempotencyStoreOptions?, CancellationToken)" />
///                 during application startup or a deploy job.
///             </description>
///         </item>
///         <item>
///             <description>
///                 <strong>Opt-in host bootstrap.</strong> Set
///                 <see cref="SqliteIdempotencyStoreOptions.EnsureSchemaCreationOnStartup" /> to <see langword="true" /> and
///                 register the SQLite idempotency storage module.
///             </description>
///         </item>
///     </list>
///     <para>
///         The idempotency schema uses version 1. Its table holds one row per key with the recorded payload, the
///         fingerprint the key was claimed with, the token fencing the current claim, UTC tick timestamps, and the flag
///         that separates a claim still in flight from a key already applied.
///     </para>
/// </remarks>
public static class SqliteIdempotencySchema
{
    /// <summary>
    ///     Gets the idempotency table schema version implemented by this package release.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    ///     Gets the component name recorded in the schema version metadata table.
    /// </summary>
    public const string ComponentName = SqliteSchemaComponents.Idempotency;

    /// <summary>
    ///     Gets the canonical SQL files shipped with the idempotency SQLite package.
    /// </summary>
    /// <remarks>
    ///     Paths are relative to the repository root, for example
    ///     <c>src/LiteBus.Commands.Storage.Sqlite/Sql/idempotency/v1/create.sql</c>. Replace
    ///     <c>{{TokenName}}</c> placeholders with quoted identifiers for your table names before running the scripts
    ///     manually, or call <see cref="GetCreateScript(SqliteIdempotencyStoreOptions?)" /> to render them.
    /// </remarks>
    public static IReadOnlyList<SqliteSchemaSqlFile> SqlFiles => SqliteIdempotencySchemaScripts.SqlFiles;

    /// <summary>
    ///     Returns the SQL script that creates the current idempotency table, indexes, and metadata table.
    /// </summary>
    /// <param name="options">The schema and table options. Defaults create <c>litebus_idempotency_keys</c>.</param>
    /// <returns>The canonical create script for <see cref="CurrentSchemaVersion" />.</returns>
    public static string GetCreateScript(SqliteIdempotencyStoreOptions? options = null)
    {
        return SqliteIdempotencySchemaScripts.GetCreateScript(options);
    }

    /// <summary>
    ///     Creates the idempotency schema when required.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The schema and table options.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when the schema reaches the expected version.</returns>
    public static Task EnsureAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteIdempotencyStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteIdempotencyStoreOptions();

        return SqliteSchemaManager.EnsureAsync(
            connectionFactory,
            options,
            SqliteIdempotencySchemaScripts.Definition,
            cancellationToken);
    }

    /// <summary>
    ///     Validates that the idempotency table matches <see cref="CurrentSchemaVersion" />.
    /// </summary>
    /// <param name="connectionFactory">The SQLite connection factory.</param>
    /// <param name="options">The schema and table options.</param>
    /// <param name="cancellationToken">A token used to cancel the operation.</param>
    /// <returns>A task that completes when validation succeeds.</returns>
    /// <exception cref="SqliteSchemaDriftException">
    ///     Thrown when the table is missing, incomplete, or recorded at an unexpected schema version.
    /// </exception>
    public static Task ValidateAsync(
        SqliteConnectionFactory connectionFactory,
        SqliteIdempotencyStoreOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);

        options ??= new SqliteIdempotencyStoreOptions();

        return SqliteSchemaManager.ValidateAsync(
            connectionFactory,
            options,
            SqliteIdempotencySchemaScripts.Definition,
            cancellationToken);
    }
}
