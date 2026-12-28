namespace LiteBus.Commands.Storage.PostgreSql;

/// <summary>
///     Embedded resource names for idempotency PostgreSQL schema SQL templates.
/// </summary>
internal static class PostgreSqlIdempotencySchemaEmbeddedSql
{
    internal const string V1Create = "idempotency/v1/create.sql";

    internal const string V1EnsureIndexes = "idempotency/v1/ensure_indexes.sql";
}
