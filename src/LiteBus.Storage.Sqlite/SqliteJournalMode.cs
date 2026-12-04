namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Controls the SQLite <c>journal_mode</c> pragma applied to opened connections.
/// </summary>
public enum SqliteJournalMode
{
    /// <summary>
    ///     Write-Ahead Logging (<c>WAL</c>). Allows concurrent readers alongside a single writer.
    /// </summary>
    Wal = 0,

    /// <summary>
    ///     Deletes the rollback journal after each transaction (<c>DELETE</c>).
    /// </summary>
    Delete = 1,

    /// <summary>
    ///     Truncates the rollback journal instead of deleting it (<c>TRUNCATE</c>).
    /// </summary>
    Truncate = 2,

    /// <summary>
    ///     Keeps the rollback journal in memory (<c>MEMORY</c>).
    /// </summary>
    Memory = 3,

    /// <summary>
    ///     Zeroes the rollback journal header instead of deleting (<c>PERSIST</c>).
    /// </summary>
    Persist = 4,

    /// <summary>
    ///     Disables the rollback journal (<c>OFF</c>). Intended for disposable scratch tests only.
    /// </summary>
    Off = 5
}
