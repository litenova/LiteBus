namespace LiteBus.Commands.Storage.Sqlite;

/// <summary>
///     Embedded resource names for idempotency SQLite schema SQL templates.
/// </summary>
internal static class SqliteIdempotencySchemaEmbeddedSql
{
    /// <summary>
    ///     The embedded resource path for the current idempotency create script.
    /// </summary>
    internal const string V1Create = "idempotency/v1/create.sql";

    /// <summary>
    ///     The embedded resource path for the version 1 idempotency index ensure script.
    /// </summary>
    internal const string V1EnsureIndexes = "idempotency/v1/ensure_indexes.sql";
}
