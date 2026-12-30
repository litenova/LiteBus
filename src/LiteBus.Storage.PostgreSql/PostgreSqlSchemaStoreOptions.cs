namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     LiteBus PostgreSQL schema version metadata table options.
/// </summary>
/// <remarks>
///     The metadata table records which physical schema version was applied to each inbox or outbox table. Applications
///     can relocate the metadata table to a dedicated schema when DBAs require operational tables to stay separate from
///     application data.
/// </remarks>
public record PostgreSqlSchemaStoreOptions
{
    /// <summary>
    ///     PostgreSQL schema that stores LiteBus schema version metadata.
    /// </summary>
    /// <value>
    ///     Default is <c>public</c>.
    /// </value>
    public string MetadataSchemaName { get; init; } = "public";

    /// <summary>
    ///     PostgreSQL table that stores LiteBus schema version metadata.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_schema_versions</c>.
    /// </value>
    public string MetadataTableName { get; init; } = "litebus_schema_versions";

    /// <summary>
    ///     Logger for schema creation, upgrade, and validation operations.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, which runs schema operations silently.
    /// </value>
    /// <remarks>
    ///     Hosting adapters can bridge this interface to application logging without adding logging package
    ///     dependencies to <c>LiteBus.Storage.PostgreSql</c>.
    /// </remarks>
    public IPostgreSqlSchemaLogger? Logger { get; init; }

    /// <summary>
    ///     Whether <see cref="PostgreSqlSchemaManager.ValidateAsync" /> verifies required indexes exist on the store
    ///     table.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    /// <remarks>
    ///     When <see langword="true" />, validation fails with <see cref="PostgreSqlSchemaDriftException" /> when an
    ///     expected index is missing. Set to <see langword="false" /> only when an external migration tool manages indexes
    ///     separately and startup should check columns and metadata only.
    /// </remarks>
    public bool ValidateIndexesOnStartup { get; init; } = true;
}
