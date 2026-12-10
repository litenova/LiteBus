using LiteBus.Storage.Sqlite;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Options for the SQLite saga store table and schema bootstrap.
/// </summary>
public sealed record SqliteSagaStoreOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions
{
    /// <summary>
    ///     Gets the saga instances table name.
    /// </summary>
    public string TableName { get; init; } = "litebus_sagas";

    /// <summary>
    ///     Gets a value indicating whether schema creation runs during host startup.
    /// </summary>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether schema validation runs during host startup.
    /// </summary>
    public bool ValidateSchemaCreationOnStartup { get; init; }
}
