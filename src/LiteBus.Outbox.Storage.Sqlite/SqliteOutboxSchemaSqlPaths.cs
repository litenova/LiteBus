namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Repository-relative paths to canonical SQL files shipped in <c>LiteBus.Outbox.Storage.Sqlite</c>.
/// </summary>
/// <remarks>
///     Copy these files directly into migration folders. Replace <c>{{TokenName}}</c> placeholders with quoted
///     identifiers for your table names, or call
///     <see cref="SqliteOutboxSchema.GetCreateScript(SqliteOutboxStoreOptions?)" /> to render them.
/// </remarks>
public static class SqliteOutboxSchemaSqlPaths
{
    /// <summary>
    ///     The repository-relative root folder for canonical SQL files in this package.
    /// </summary>
    private const string Root = "src/LiteBus.Outbox.Storage.Sqlite/Sql/";

    /// <summary>
    ///     Creates the version 1 outbox table and indexes.
    /// </summary>
    public const string V1Create = Root + "outbox/v1/create.sql";

    /// <summary>
    ///     Ensures the current outbox indexes exist.
    /// </summary>
    public const string V1EnsureIndexes = Root + "outbox/v1/ensure_indexes.sql";
}
