namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Embedded SQL resource paths used by the shared SQLite schema loader.
/// </summary>
internal static class SqliteSchemaEmbeddedSql
{
    internal const string MetadataCreate = "metadata/create.sql";

    internal const string MetadataSelectVersion = "metadata/select_version.sql";

    internal const string MetadataUpsertVersion = "metadata/upsert_version.sql";

    internal const string InspectorTableExists = "inspector/table_exists.sql";

    internal const string InspectorIndexExists = "inspector/index_exists.sql";
}
