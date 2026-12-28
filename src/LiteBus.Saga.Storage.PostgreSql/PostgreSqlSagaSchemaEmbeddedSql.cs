namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     Embedded resource names for saga PostgreSQL schema SQL templates.
/// </summary>
internal static class PostgreSqlSagaSchemaEmbeddedSql
{
    internal const string V1Create = "saga/v1/create.sql";

    internal const string V1EnsureIndexes = "saga/v1/ensure_indexes.sql";

    internal const string V2Create = "saga/v2/create.sql";

    internal const string V2EnsureIndexes = "saga/v2/ensure_indexes.sql";

    internal const string V2Upgrade = "saga/v2/upgrade.sql";
}
