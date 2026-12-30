using System;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Bundles the connection, transaction, options, component metadata, table references, and logger used by SQLite
///     schema operations.
/// </summary>
internal sealed class SqliteSchemaOperationContext
{
    private SqliteSchemaOperationContext(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        ISqliteStoreTableOptions options,
        string component,
        SqliteTableReference storeTable,
        SqliteTableReference metadataTable,
        SqliteComponentSchemaDefinition? definition,
        ISqliteSchemaLogger logger)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(component);
        ArgumentNullException.ThrowIfNull(logger);

        Connection = connection;
        Transaction = transaction;
        Options = options;
        Component = component;
        StoreTable = storeTable;
        MetadataTable = metadataTable;
        Definition = definition;
        Logger = logger;
    }

    public SqliteConnection Connection { get; }

    public SqliteTransaction? Transaction { get; }

    public ISqliteStoreTableOptions Options { get; }

    public SqliteComponentSchemaDefinition? Definition { get; }

    public string Component { get; }

    public SqliteTableReference StoreTable { get; }

    public SqliteTableReference MetadataTable { get; }

    public ISqliteSchemaLogger Logger { get; }

    /// <summary>
    ///     Creates a schema operation context for one component definition and store table.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="options">The store table and metadata options.</param>
    /// <param name="definition">The component schema definition.</param>
    /// <param name="logger">The optional schema logger.</param>
    /// <returns>The schema operation context.</returns>
    public static SqliteSchemaOperationContext ForComponent(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        ISqliteStoreTableOptions options,
        SqliteComponentSchemaDefinition definition,
        ISqliteSchemaLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(definition);

        return new SqliteSchemaOperationContext(
            connection,
            transaction,
            options,
            definition.Component,
            SqliteTableReference.ForStore(options),
            SqliteTableReference.ForMetadata(options),
            definition,
            logger ?? NullSqliteSchemaLogger.Instance);
    }

    /// <summary>
    ///     Creates a schema operation context for version metadata reads and writes on one table.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="transaction">The optional enclosing SQLite transaction.</param>
    /// <param name="options">The store table and metadata options.</param>
    /// <param name="component">The LiteBus store component name.</param>
    /// <param name="table">The physical table whose version is read or written.</param>
    /// <param name="logger">The schema logger.</param>
    /// <returns>The schema operation context.</returns>
    public static SqliteSchemaOperationContext ForVersionLookup(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        ISqliteStoreTableOptions options,
        string component,
        SqliteTableReference table,
        ISqliteSchemaLogger logger)
    {
        return new SqliteSchemaOperationContext(
            connection,
            transaction,
            options,
            component,
            table,
            SqliteTableReference.ForMetadata(options),
            null,
            logger);
    }
}
