namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Repository-relative paths to canonical lease SQL files shipped in
///     <c>LiteBus.Commands.Recurring.Storage.Sqlite</c>.
/// </summary>
public static class SqliteRecurringLeaseSchemaSqlPaths
{
    /// <summary>
    ///     The repository-relative root folder for canonical SQL files in this package.
    /// </summary>
    private const string Root = "src/LiteBus.Commands.Recurring.Storage.Sqlite/Sql/";

    /// <summary>
    ///     Creates the version 1 recurring leases table.
    /// </summary>
    public const string V1Create = Root + "recurring/v1/create.sql";

    /// <summary>
    ///     Ensures the current recurring lease indexes exist.
    /// </summary>
    public const string V1EnsureIndexes = Root + "recurring/v1/ensure_indexes.sql";
}
