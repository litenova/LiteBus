using System;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     A no-op logger used when schema operations do not configure logging explicitly.
/// </summary>
public sealed class NullSqliteSchemaLogger : ISqliteSchemaLogger
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="NullSqliteSchemaLogger" /> class.
    /// </summary>
    private NullSqliteSchemaLogger()
    {
    }

    /// <summary>
    ///     Gets the shared null logger instance.
    /// </summary>
    public static NullSqliteSchemaLogger Instance { get; } = new();

    /// <inheritdoc />
    public void Log(SqliteSchemaLogLevel level, string message, Exception? exception = null)
    {
    }
}
