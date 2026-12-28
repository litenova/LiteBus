namespace LiteBus.Commands.Recurring.Storage.Sqlite;

/// <summary>
///     Embedded resource names for recurring lease SQLite schema SQL templates.
/// </summary>
internal static class SqliteRecurringLeaseSchemaEmbeddedSql
{
    internal const string V1Create = "recurring/v1/create.sql";

    internal const string V1EnsureIndexes = "recurring/v1/ensure_indexes.sql";
}
