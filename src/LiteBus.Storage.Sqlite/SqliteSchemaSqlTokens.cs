using System.Collections.Generic;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Builds placeholder token maps for embedded SQLite SQL templates.
/// </summary>
internal static class SqliteSchemaSqlTokens
{
    internal static Dictionary<string, string> ForMetadata(ISqliteStoreTableOptions options)
    {
        return new Dictionary<string, string>
        {
            ["QualifiedMetadataTableName"] = SqliteIdentifier.Quote(options.MetadataTableName)
        };
    }

    internal static Dictionary<string, string> ForStoreTable(ISqliteStoreTableOptions options)
    {
        return new Dictionary<string, string>
        {
            ["QualifiedTableName"] = SqliteIdentifier.Quote(options.TableName)
        };
    }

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
