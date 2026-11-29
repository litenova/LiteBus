namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Identifies a SQLite store table and the schema metadata options used during bootstrap.
/// </summary>
public interface ISqliteStoreTableOptions
{
    /// <summary>
    ///     Gets the SQLite table name that stores component rows.
    /// </summary>
    string TableName { get; }

    /// <summary>
    ///     Gets the SQLite table name that stores LiteBus schema version metadata.
    /// </summary>
    string MetadataTableName { get; }

    /// <summary>
    ///     Gets the optional logger for schema operations.
    /// </summary>
    ISqliteSchemaLogger? Logger { get; }
}
