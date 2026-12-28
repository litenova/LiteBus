using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Connection string or existing connection, plus pragma settings, for a SQLite storage module.
/// </summary>
public sealed record SqliteConnectionOptions
{
    /// <summary>
    ///     Connection string the module uses to open its own connections.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. Set it when <see cref="ExistingConnection" /> is unset.
    /// </value>
    public string? ConnectionString { get; init; }

    /// <summary>
    ///     Caller-supplied open connection the module shares without taking ownership.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default, which makes the module open its own connections.
    /// </value>
    public SqliteConnection? ExistingConnection { get; init; }

    /// <summary>
    ///     Pragma and concurrency retry options applied to opened connections.
    /// </summary>
    /// <value>
    ///     A new <see cref="SqlitePragmaOptions" /> instance by default.
    /// </value>
    public SqlitePragmaOptions PragmaOptions { get; init; } = new();
}
