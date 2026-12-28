using LiteBus.Storage.PostgreSql;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     PostgreSQL saga store table and schema bootstrap options.
/// </summary>
public sealed record PostgreSqlSagaStoreOptions : PostgreSqlSchemaStoreOptions, IPostgreSqlStoreTableOptions
{
    /// <summary>
    ///     PostgreSQL schema that contains the saga instances table.
    /// </summary>
    /// <value>
    ///     Default is <c>public</c>.
    /// </value>
    public string SchemaName { get; init; } = "public";

    /// <summary>
    ///     Name of the saga instances table.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_saga_instances</c>.
    /// </value>
    public string TableName { get; init; } = "litebus_saga_instances";

    /// <summary>
    ///     Whether schema creation runs during host startup.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Whether schema validation runs during host startup.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> by default.
    /// </value>
    public bool ValidateSchemaCreationOnStartup { get; init; }
}
