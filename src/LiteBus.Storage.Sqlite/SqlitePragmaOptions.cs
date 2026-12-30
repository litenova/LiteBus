using System;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Configures SQLite pragmas, write-gate serialization, and transient busy retry behavior.
/// </summary>
public sealed record SqlitePragmaOptions
{
    /// <summary>
    ///     Journal mode applied when a connection opens.
    /// </summary>
    /// <value>
    ///     <see cref="SqliteJournalMode.Wal" /> by default.
    /// </value>
    public SqliteJournalMode JournalMode { get; init; } = SqliteJournalMode.Wal;

    /// <summary>
    ///     Synchronous durability level applied to opened connections.
    /// </summary>
    /// <value>
    ///     <see cref="SqliteSynchronousMode.Normal" /> by default.
    /// </value>
    public SqliteSynchronousMode SynchronousMode { get; init; } = SqliteSynchronousMode.Normal;

    /// <summary>
    ///     SQLite <c>busy_timeout</c> applied to opened connections.
    /// </summary>
    /// <value>
    ///     Default is <c>15000</c> milliseconds.
    /// </value>
    public int BusyTimeoutMs { get; init; } = 15000;

    /// <summary>
    ///     Whether <c>PRAGMA foreign_keys = ON;</c> applies to opened connections.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool ForeignKeys { get; init; } = true;

    /// <summary>
    ///     Whether writes in this process serialize through a per-database
    ///     <see cref="System.Threading.SemaphoreSlim" /> before opening <c>BEGIN IMMEDIATE</c>.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool EnableInProcessWriteGate { get; init; } = true;

    /// <summary>
    ///     Maximum retry attempts when SQLite returns <c>SQLITE_BUSY</c> or <c>SQLITE_LOCKED</c>.
    /// </summary>
    /// <value>
    ///     Default is <c>6</c> attempts.
    /// </value>
    public int MaxRetryAttempts { get; init; } = 6;

    /// <summary>
    ///     Delay before the first retry of a busy SQLite operation.
    /// </summary>
    /// <value>
    ///     Default is 15 milliseconds.
    /// </value>
    public TimeSpan InitialRetryDelay { get; init; } = TimeSpan.FromMilliseconds(15);

    /// <summary>
    ///     Maximum delay between retries on transient busy faults.
    /// </summary>
    /// <value>
    ///     Default is 250 milliseconds.
    /// </value>
    public TimeSpan MaxRetryDelay { get; init; } = TimeSpan.FromMilliseconds(250);
}
