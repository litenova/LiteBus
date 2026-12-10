using System;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Identifies one SQLite table used by LiteBus store or metadata operations.
/// </summary>
public sealed record SqliteTableReference
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteTableReference" /> class.
    /// </summary>
    /// <param name="tableName">The unquoted SQLite table name.</param>
    public SqliteTableReference(string tableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        TableName = tableName;
    }

    /// <summary>
    ///     Gets the unquoted SQLite table name.
    /// </summary>
    public string TableName { get; }

    /// <summary>
    ///     Gets the quoted SQLite table identifier.
    /// </summary>
    public string QuotedName => SqliteIdentifier.Quote(TableName);

    /// <summary>
    ///     Creates a reference to the store table described by <paramref name="options" />.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>A table reference for the physical store table.</returns>
    public static SqliteTableReference ForStore(ISqliteStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new SqliteTableReference(options.TableName);
    }

    /// <summary>
    ///     Creates a reference to the LiteBus schema version metadata table described by <paramref name="options" />.
    /// </summary>
    /// <param name="options">The store table and metadata options.</param>
    /// <returns>A table reference for the schema metadata table.</returns>
    public static SqliteTableReference ForMetadata(ISqliteStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new SqliteTableReference(options.MetadataTableName);
    }

    /// <summary>
    ///     Creates a table reference from an explicit table name.
    /// </summary>
    /// <param name="tableName">The unquoted SQLite table name.</param>
    /// <returns>The table reference.</returns>
    public static SqliteTableReference Create(string tableName)
    {
        return new SqliteTableReference(tableName);
    }
}
