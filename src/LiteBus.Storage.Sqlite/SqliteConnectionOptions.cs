using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Supplies the connection string or existing connection used by a LiteBus SQLite storage module.
/// </summary>
public sealed record SqliteConnectionOptions
{
    /// <summary>
    ///     Gets the SQLite connection string used when the module opens its own connections.
    /// </summary>
    public string? ConnectionString { get; init; }

    /// <summary>
    ///     Gets a caller-supplied open connection that the module shares without taking ownership.
    /// </summary>
    public SqliteConnection? ExistingConnection { get; init; }

    /// <summary>
    ///     Gets the pragma and concurrency retry options applied to connections.
    /// </summary>
    public SqlitePragmaOptions PragmaOptions { get; init; } = new();
}
