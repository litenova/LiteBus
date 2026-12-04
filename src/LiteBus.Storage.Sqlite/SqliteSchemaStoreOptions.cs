namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Defines options for the LiteBus SQLite schema version metadata table.
/// </summary>
public record SqliteSchemaStoreOptions
{
    /// <summary>
    ///     Gets the SQLite table that stores LiteBus schema version metadata.
    /// </summary>
    public string MetadataTableName { get; init; } = "litebus_schema_versions";

    /// <summary>
    ///     Gets the optional logger for schema creation, upgrade, and validation operations.
    /// </summary>
    public ISqliteSchemaLogger? Logger { get; init; }

    /// <summary>
    ///     Gets a value indicating whether <see cref="SqliteSchemaManager.ValidateAsync" /> verifies required indexes
    ///     exist on the store table.
    /// </summary>
    public bool ValidateIndexesOnStartup { get; init; } = true;
}
