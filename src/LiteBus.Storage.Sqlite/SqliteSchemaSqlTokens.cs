using System.Collections.Generic;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Builds placeholder token maps for embedded SQLite SQL templates.
/// </summary>
internal static class SqliteSchemaSqlTokens
{
    /// <summary>
    ///     Builds placeholder tokens for metadata table SQL templates.
    /// </summary>
    /// <param name="options">The store options that supply the metadata table name.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    internal static Dictionary<string, string> ForMetadata(ISqliteStoreTableOptions options)
    {
        return new Dictionary<string, string>
        {
            ["QualifiedMetadataTableName"] = SqliteIdentifier.Quote(options.MetadataTableName)
        };
    }

    /// <summary>
    ///     Builds placeholder tokens for a SQLite store table.
    /// </summary>
    /// <param name="options">The store options that supply the table name.</param>
    /// <returns>The token map keyed by placeholder name without braces.</returns>
    internal static Dictionary<string, string> ForStoreTable(ISqliteStoreTableOptions options)
    {
        return new Dictionary<string, string>
        {
            ["QualifiedTableName"] = SqliteIdentifier.Quote(options.TableName)
        };
    }

    /// <summary>
    ///     Combines two token maps, with values from <paramref name="second" /> overriding duplicates.
    /// </summary>
    /// <param name="first">The first token map.</param>
    /// <param name="second">The second token map whose values take precedence.</param>
    /// <returns>A merged token map.</returns>
    internal static Dictionary<string, string> Merge(
        IReadOnlyDictionary<string, string> first,
        IReadOnlyDictionary<string, string> second)
    {
        var tokens = new Dictionary<string, string>(first);

        foreach (var (key, value) in second)
        {
            tokens[key] = value;
        }

        return tokens;
    }
}
