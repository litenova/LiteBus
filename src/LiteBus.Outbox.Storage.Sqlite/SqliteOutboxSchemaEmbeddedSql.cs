namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Embedded SQL resource paths used by <see cref="SqliteOutboxSchemaScripts" /> at runtime.
/// </summary>
/// <remarks>
///     These paths map to manifest resource names such as
///     <c>LiteBus.Outbox.Storage.Sqlite.Sql.outbox.v1.create.sql</c>. For copy-paste migration ownership, use the
///     repository or NuGet paths from <see cref="SqliteOutboxSchemaSqlPaths" /> instead.
/// </remarks>
internal static class SqliteOutboxSchemaEmbeddedSql
{
    internal const string V1Create = "outbox/v1/create.sql";

    internal const string V1EnsureIndexes = "outbox/v1/ensure_indexes.sql";
}
