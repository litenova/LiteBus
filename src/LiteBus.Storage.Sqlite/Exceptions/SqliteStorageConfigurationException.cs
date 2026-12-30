using System;

namespace LiteBus.Storage.Sqlite.Exceptions;

/// <summary>
///     Thrown when SQLite storage configuration or embedded SQL resources are invalid.
/// </summary>
public sealed class SqliteStorageConfigurationException : Exception
{
    /// <summary>
    ///     Creates a configuration exception with a descriptive message.
    /// </summary>
    /// <param name="message">Message that names the invalid configuration or missing resource.</param>
    public SqliteStorageConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates a configuration exception that wraps the underlying failure.
    /// </summary>
    /// <param name="message">Message that names the invalid configuration or missing resource.</param>
    /// <param name="innerException">The underlying exception that caused this failure.</param>
    public SqliteStorageConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
