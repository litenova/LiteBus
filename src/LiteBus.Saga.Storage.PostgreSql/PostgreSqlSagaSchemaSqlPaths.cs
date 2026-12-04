namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     Repository-relative paths to canonical SQL files shipped in <c>LiteBus.Saga.Storage.PostgreSql</c>.
/// </summary>
/// <remarks>
///     Copy these files directly into Flyway, Liquibase, or DBA-owned migration folders. Replace
///     <c>{{TokenName}}</c> placeholders with quoted identifiers for your schema and table names, or call
///     <see cref="PostgreSqlSagaSchema.GetCreateScript(PostgreSqlSagaStoreOptions?)" /> to render them.
/// </remarks>
public static class PostgreSqlSagaSchemaSqlPaths
{
    /// <summary>
    ///     The repository-relative root folder for canonical SQL files in this package.
    /// </summary>
    private const string Root = "src/LiteBus.Saga.Storage.PostgreSql/Sql/";

    /// <summary>
    ///     Creates the version 1 saga instances table.
    /// </summary>
    public const string V1Create = Root + "saga/v1/create.sql";

    /// <summary>
    ///     Ensures the current saga indexes exist.
    /// </summary>
    public const string V1EnsureIndexes = Root + "saga/v1/ensure_indexes.sql";

    /// <summary>
    ///     Creates the version 2 saga instances table with lifecycle state columns.
    /// </summary>
    public const string V2Create = Root + "saga/v2/create.sql";

    /// <summary>
    ///     Ensures the current saga indexes exist, including the lifecycle state index.
    /// </summary>
    public const string V2EnsureIndexes = Root + "saga/v2/ensure_indexes.sql";

    /// <summary>
    ///     Upgrades a version 1 saga instances table to version 2 by adding lifecycle state columns.
    /// </summary>
    public const string V2Upgrade = Root + "saga/v2/upgrade.sql";
}
