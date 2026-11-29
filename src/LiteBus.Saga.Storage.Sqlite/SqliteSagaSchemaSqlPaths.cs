namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Repository-relative paths to canonical SQL files shipped in <c>LiteBus.Saga.Storage.Sqlite</c>.
/// </summary>
/// <remarks>
///     Copy these files directly into migration pipelines or call
///     <see cref="SqliteSagaSchema.GetCreateScript(SqliteSagaStoreOptions?)" /> to render <c>{{TokenName}}</c>
///     placeholders with quoted identifiers for your configured table name.
/// </remarks>
public static class SqliteSagaSchemaSqlPaths
{
    /// <summary>
    ///     The repository-relative root folder for canonical SQL files in this package.
    /// </summary>
    private const string Root = "src/LiteBus.Saga.Storage.Sqlite/Sql/";

    /// <summary>
    ///     Creates the version 1 saga instances table.
    /// </summary>
    public const string V1Create = Root + "saga/v1/create.sql";

    /// <summary>
    ///     Ensures the current saga indexes exist.
    /// </summary>
    public const string V1EnsureIndexes = Root + "saga/v1/ensure_indexes.sql";
}
