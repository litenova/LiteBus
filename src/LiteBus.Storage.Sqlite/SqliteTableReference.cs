using System;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Identifies one SQLite table used by LiteBus store or metadata operations.
/// </summary>
public sealed record SqliteTableReference
{
    /// <summary>
    ///     Creates a reference to a SQLite table by unquoted name.
    /// </summary>
    /// <param name="tableName">Unquoted SQLite table name.</param>
    /// <exception cref="ArgumentException"><paramref name="tableName" /> is null, empty, or whitespace.</exception>
    public SqliteTableReference(string tableName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(tableName);
        TableName = tableName;
    }

    /// <summary>
    ///     Unquoted SQLite table name.
    /// </summary>
    public string TableName { get; }

    /// <summary>
    ///     Quoted SQLite table identifier.
    /// </summary>
    public string QuotedName => SqliteIdentifier.Quote(TableName);

    /// <summary>
    ///     Creates a reference to the store table described by <paramref name="options" />.
    /// </summary>
    /// <param name="options">Store table and metadata options.</param>
    /// <returns>Reference to the physical store table named by <paramref name="options" />.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public static SqliteTableReference ForStore(ISqliteStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new SqliteTableReference(options.TableName);
    }

    /// <summary>
    ///     Creates a reference to the LiteBus schema version metadata table described by <paramref name="options" />.
    /// </summary>
    /// <param name="options">Store table and metadata options.</param>
    /// <returns>Reference to the schema metadata table named by <paramref name="options" />.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public static SqliteTableReference ForMetadata(ISqliteStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new SqliteTableReference(options.MetadataTableName);
    }

    /// <summary>
    ///     Creates a table reference from an explicit table name.
    /// </summary>
    /// <param name="tableName">Unquoted SQLite table name.</param>
    /// <returns>Reference to the named table.</returns>
    /// <exception cref="ArgumentException"><paramref name="tableName" /> is null, empty, or whitespace.</exception>
    public static SqliteTableReference Create(string tableName)
    {
        return new SqliteTableReference(tableName);
    }
}
