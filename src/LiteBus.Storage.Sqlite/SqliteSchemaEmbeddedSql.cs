namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Embedded SQL resource paths used by the shared SQLite schema loader.
/// </summary>
internal static class SqliteSchemaEmbeddedSql
{
    /// <summary>
    ///     Embedded resource path for metadata table creation SQL.
    /// </summary>
    internal const string MetadataCreate = "metadata/create.sql";

    /// <summary>
    ///     Embedded resource path for metadata version lookup SQL.
    /// </summary>
    internal const string MetadataSelectVersion = "metadata/select_version.sql";

    /// <summary>
    ///     Embedded resource path for metadata version upsert SQL.
    /// </summary>
    internal const string MetadataUpsertVersion = "metadata/upsert_version.sql";

    /// <summary>
    ///     Embedded resource path for table existence inspection SQL.
    /// </summary>
    internal const string InspectorTableExists = "inspector/table_exists.sql";

    /// <summary>
    ///     Embedded resource path for index existence inspection SQL.
    /// </summary>
    internal const string InspectorIndexExists = "inspector/index_exists.sql";
}
