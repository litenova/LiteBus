using System;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Configures SQLite pragmas, write-gate serialization, and transient busy retry behavior.
/// </summary>
public sealed record SqlitePragmaOptions
{
    /// <summary>
    ///     Gets the journal mode applied when initializing a connection.
    /// </summary>
    public SqliteJournalMode JournalMode { get; init; } = SqliteJournalMode.Wal;

    /// <summary>
    ///     Gets the synchronous durability level applied to opened connections.
    /// </summary>
    public SqliteSynchronousMode SynchronousMode { get; init; } = SqliteSynchronousMode.Normal;

    /// <summary>
    ///     Gets the SQLite <c>busy_timeout</c> in milliseconds.
    /// </summary>
    public int BusyTimeoutMs { get; init; } = 15000;

    /// <summary>
    ///     Gets a value indicating whether <c>PRAGMA foreign_keys = ON;</c> is applied to opened connections.
    /// </summary>
    public bool ForeignKeys { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether writes within the current process serialize through a per-database
    ///     <see cref="System.Threading.SemaphoreSlim" /> before opening <c>BEGIN IMMEDIATE</c>.
    /// </summary>
    public bool EnableInProcessWriteGate { get; init; } = true;

    /// <summary>
    ///     Gets the maximum number of retry attempts when SQLite returns <c>SQLITE_BUSY</c> or <c>SQLITE_LOCKED</c>.
    /// </summary>
    public int MaxRetryAttempts { get; init; } = 6;

    /// <summary>
    ///     Gets the initial delay before retrying a busy SQLite operation.
    /// </summary>
    public TimeSpan InitialRetryDelay { get; init; } = TimeSpan.FromMilliseconds(15);

    /// <summary>
    ///     Gets the maximum delay between retries on transient busy faults.
    /// </summary>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromMilliseconds(250);
}
