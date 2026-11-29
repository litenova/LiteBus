using System;

namespace LiteBus.Storage.Sqlite.Exceptions;

/// <summary>
///     Thrown when a SQLite storage operation exceeds its allowed wait time or retry budget.
/// </summary>
public sealed class SqliteStorageTimeoutException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteStorageTimeoutException" /> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    public SqliteStorageTimeoutException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteStorageTimeoutException" /> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this error.</param>
    public SqliteStorageTimeoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
