namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Repository-relative paths to canonical occurrence SQL files shipped in
///     <c>LiteBus.Commands.Recurring.Storage.Sqlite</c>.
/// </summary>
public static class SqliteRecurringOccurrenceSchemaSqlPaths
{
    /// <summary>
    ///     The repository-relative root folder for canonical SQL files in this package.
    /// </summary>
    private const string Root = "src/LiteBus.Commands.Recurring.Storage.Sqlite/Sql/";

    /// <summary>
    ///     Creates the version 1 recurring occurrences table.
    /// </summary>
    public const string V1Create = Root + "recurring/v1/occurrences_create.sql";

    /// <summary>
    ///     Ensures the current recurring occurrence indexes exist.
    /// </summary>
    public const string V1EnsureIndexes = Root + "recurring/v1/occurrences_ensure_indexes.sql";
}
