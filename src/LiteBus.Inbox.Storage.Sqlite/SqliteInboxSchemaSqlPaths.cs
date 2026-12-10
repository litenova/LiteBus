namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Repository-relative paths to canonical SQL files shipped in <c>LiteBus.Inbox.Storage.Sqlite</c>.
/// </summary>
/// <remarks>
///     Copy these files directly into migration folders. Replace <c>{{TokenName}}</c> placeholders with quoted
///     identifiers for your table and index names, or call
///     <see cref="SqliteInboxSchema.GetCreateScript(SqliteInboxStoreOptions?)" /> to render them.
/// </remarks>
public static class SqliteInboxSchemaSqlPaths
{
    /// <summary>
    ///     The repository-relative root folder for canonical SQL files in this package.
    /// </summary>
    private const string Root = "src/LiteBus.Inbox.Storage.Sqlite/Sql/";

    /// <summary>
    ///     Creates the version 1 inbox table and indexes.
    /// </summary>
    public const string V1Create = Root + "inbox/v1/create.sql";

    /// <summary>
    ///     Ensures the current inbox indexes exist.
    /// </summary>
    public const string V1EnsureIndexes = Root + "inbox/v1/ensure_indexes.sql";
}
