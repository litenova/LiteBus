namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Embedded resource names for idempotency SQLite schema SQL templates.
/// </summary>
internal static class SqliteIdempotencySchemaEmbeddedSql
{
    internal const string V1Create = "idempotency/v1/create.sql";

    internal const string V1EnsureIndexes = "idempotency/v1/ensure_indexes.sql";
}
