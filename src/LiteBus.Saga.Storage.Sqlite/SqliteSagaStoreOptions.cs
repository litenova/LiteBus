using LiteBus.Storage.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     SQLite saga table name and schema startup options.
/// </summary>
public sealed record SqliteSagaStoreOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions
{
    /// <summary>
    ///     SQLite table that stores saga instances.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_sagas</c>.
    /// </value>
    public string TableName { get; init; } = "litebus_sagas";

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
