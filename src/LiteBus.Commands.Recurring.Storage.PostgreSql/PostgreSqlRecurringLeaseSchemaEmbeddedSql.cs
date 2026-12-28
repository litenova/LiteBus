namespace LiteBus.Commands.Recurring.Storage.PostgreSql;

/// <summary>
///     Embedded resource names for recurring lease PostgreSQL schema SQL templates.
/// </summary>
internal static class PostgreSqlRecurringLeaseSchemaEmbeddedSql
{
    internal const string V1Create = "recurring/v1/create.sql";

    internal const string V1EnsureIndexes = "recurring/v1/ensure_indexes.sql";
}
