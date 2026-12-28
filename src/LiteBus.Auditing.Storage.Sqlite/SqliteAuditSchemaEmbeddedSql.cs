namespace LiteBus.Auditing.Storage.Sqlite;

/// <summary>
///     Embedded resource names for audit SQLite schema SQL templates.
/// </summary>
internal static class SqliteAuditSchemaEmbeddedSql
{
    internal const string V1Create = "audit/v1/create.sql";

    internal const string V1EnsureIndexes = "audit/v1/ensure_indexes.sql";
}
