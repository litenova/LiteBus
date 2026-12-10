namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Repository-relative paths to canonical SQL files shipped in <c>LiteBus.Auditing.Storage.Sqlite</c>.
/// </summary>
/// <remarks>
///     Copy these files directly into migration pipelines or call
///     <see cref="SqliteAuditSchema.GetCreateScript(SqliteAuditStoreOptions?)" /> to render <c>{{TokenName}}</c>
///     placeholders with quoted identifiers for your configured table names.
/// </remarks>
public static class SqliteAuditSchemaSqlPaths
{
    /// <summary>
    ///     The repository-relative root folder for canonical SQL files in this package.
    /// </summary>
    private const string Root = "src/LiteBus.Auditing.Storage.Sqlite/Sql/";

    /// <summary>
    ///     Creates the version 1 audit records, heads, and checkpoints tables.
    /// </summary>
    public const string V1Create = Root + "audit/v1/create.sql";

    /// <summary>
    ///     Ensures the current audit indexes exist.
    /// </summary>
    public const string V1EnsureIndexes = Root + "audit/v1/ensure_indexes.sql";
}
