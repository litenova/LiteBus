using System;

namespace LiteBus.Storage.Sqlite.Exceptions;

/// <summary>
///     Thrown when SQLite storage configuration or embedded SQL resources are invalid.
/// </summary>
public sealed class SqliteStorageConfigurationException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteStorageConfigurationException" /> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    public SqliteStorageConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteStorageConfigurationException" /> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    /// <param name="innerException">The exception that caused this error.</param>
    public SqliteStorageConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
