using System;
using Npgsql;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     Bundles the connection, options, component metadata, table references, and logger used by schema operations.
/// </summary>
/// <remarks>
///     Carries the connection, options, component metadata, table references, and logger so schema operations do
///     not repeat those parameters.
/// </remarks>
internal sealed class PostgreSqlSchemaOperationContext
{
    private PostgreSqlSchemaOperationContext(
        NpgsqlConnection connection,
        IPostgreSqlStoreTableOptions options,
        string component,
        PostgreSqlTableReference storeTable,
        PostgreSqlTableReference metadataTable,
        PostgreSqlComponentSchemaDefinition? definition,
        IPostgreSqlSchemaLogger logger)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(component);
        ArgumentNullException.ThrowIfNull(logger);

        Connection = connection;
        Options = options;
        Component = component;
        StoreTable = storeTable;
        MetadataTable = metadataTable;
        Definition = definition;
        Logger = logger;
    }

    public NpgsqlConnection Connection { get; }

    public IPostgreSqlStoreTableOptions Options { get; }

    public PostgreSqlComponentSchemaDefinition? Definition { get; }

    public string Component { get; }

    public PostgreSqlTableReference StoreTable { get; }

    public PostgreSqlTableReference MetadataTable { get; }

    public IPostgreSqlSchemaLogger Logger { get; }

    /// <summary>
    ///     Creates a schema operation context from store table options.
    /// </summary>
    /// <param name="options">The store options that supply schema and table names.</param>
    /// <returns>The table references and options shared by schema operations.</returns>
    public static (PostgreSqlTableReference StoreTable, PostgreSqlTableReference MetadataTable) FromOptions(
        IPostgreSqlStoreTableOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        return (PostgreSqlTableReference.ForStore(options), PostgreSqlTableReference.ForMetadata(options));
    }

    /// <summary>
    ///     Creates a schema operation context for one component definition and store table.
    /// </summary>
    /// <param name="connection">The open PostgreSQL connection.</param>
    /// <param name="options">The store table and metadata options.</param>
    /// <param name="definition">The component schema definition that supplies version metadata.</param>
    /// <param name="logger">The optional schema logger; when <see langword="null" />, operations run silently.</param>
    /// <returns>The schema operation context.</returns>
    public static PostgreSqlSchemaOperationContext ForComponent(
        NpgsqlConnection connection,
        IPostgreSqlStoreTableOptions options,
        PostgreSqlComponentSchemaDefinition definition,
        IPostgreSqlSchemaLogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var (storeTable, metadataTable) = FromOptions(options);

        return new PostgreSqlSchemaOperationContext(
            connection,
            options,
            definition.Component,
            storeTable,
            metadataTable,
            definition,
            logger ?? NullPostgreSqlSchemaLogger.Instance);
    }

    /// <summary>
    ///     Creates a schema operation context for version metadata reads and writes on one table.
    /// </summary>
    /// <param name="connection">The open PostgreSQL connection.</param>
    /// <param name="options">The store table and metadata options.</param>
    /// <param name="component">The LiteBus store component name.</param>
    /// <param name="table">The physical table whose version is read or written.</param>
    /// <param name="logger">The schema logger that receives operational output.</param>
    /// <returns>The schema operation context.</returns>
    public static PostgreSqlSchemaOperationContext ForVersionLookup(
        NpgsqlConnection connection,
        IPostgreSqlStoreTableOptions options,
        string component,
        PostgreSqlTableReference table,
        IPostgreSqlSchemaLogger logger)
    {
        return new PostgreSqlSchemaOperationContext(
            connection,
            options,
            component,
            table,
            PostgreSqlTableReference.ForMetadata(options),
            null,
            logger);
    }
}
