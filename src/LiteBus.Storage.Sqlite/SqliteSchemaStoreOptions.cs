namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Schema version metadata table name, schema logger, and index validation options.
/// </summary>
public record SqliteSchemaStoreOptions
{
    /// <summary>
    ///     SQLite table that stores LiteBus schema version metadata.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_schema_versions</c>.
    /// </value>
    public string MetadataTableName { get; init; } = "litebus_schema_versions";

    /// <summary>
    ///     Logger for schema creation, upgrade, and validation operations.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, which disables schema operation logging.
    /// </value>
    public ISqliteSchemaLogger? Logger { get; init; }

    /// <summary>
    ///     Whether <see cref="SqliteSchemaManager.ValidateAsync" /> verifies required indexes exist on the store table.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool ValidateIndexesOnStartup { get; init; } = true;
}
