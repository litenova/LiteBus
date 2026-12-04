using System;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Receives log messages from LiteBus SQLite schema creation, upgrade, and validation operations.
/// </summary>
public interface ISqliteSchemaLogger
{
    /// <summary>
    ///     Writes one schema operation log entry.
    /// </summary>
    /// <param name="level">The log level.</param>
    /// <param name="message">The message text.</param>
    /// <param name="exception">An optional exception associated with the entry.</param>
    void Log(SqliteSchemaLogLevel level, string message, Exception? exception = null);
}
