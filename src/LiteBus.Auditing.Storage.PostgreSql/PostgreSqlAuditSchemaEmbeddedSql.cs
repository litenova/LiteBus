namespace LiteBus.Auditing.Storage.PostgreSql;

/// <summary>
///     Embedded resource names for audit PostgreSQL schema SQL templates.
/// </summary>
internal static class PostgreSqlAuditSchemaEmbeddedSql
{
    internal const string V1Create = "audit/v1/create.sql";

    internal const string V1EnsureIndexes = "audit/v1/ensure_indexes.sql";
}
