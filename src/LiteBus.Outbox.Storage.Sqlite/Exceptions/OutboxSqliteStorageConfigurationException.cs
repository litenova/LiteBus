using System;

namespace LiteBus.Outbox.Storage.Sqlite.Exceptions;

/// <summary>
///     Thrown when SQLite outbox storage module configuration is invalid.
/// </summary>
public sealed class OutboxSqliteStorageConfigurationException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="OutboxSqliteStorageConfigurationException" /> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    public OutboxSqliteStorageConfigurationException(string message)
        : base(message)
    {
    }
}
