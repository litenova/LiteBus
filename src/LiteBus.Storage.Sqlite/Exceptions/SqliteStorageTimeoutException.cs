using System;

namespace LiteBus.Storage.Sqlite.Exceptions;

/// <summary>
///     Thrown when a SQLite storage operation exceeds its allowed wait time or retry budget.
/// </summary>
public sealed class SqliteStorageTimeoutException : Exception
{
    /// <summary>
    ///     Creates a timeout exception with a descriptive message.
    /// </summary>
    /// <param name="message">Message that names the operation that exceeded its wait or retry budget.</param>
    public SqliteStorageTimeoutException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates a timeout exception that wraps the underlying failure.
    /// </summary>
    /// <param name="message">Message that names the operation that exceeded its wait or retry budget.</param>
    /// <param name="innerException">The underlying exception that caused this failure.</param>
    public SqliteStorageTimeoutException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
