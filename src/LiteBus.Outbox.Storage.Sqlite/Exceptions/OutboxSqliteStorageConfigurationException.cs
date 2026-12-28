using System;

namespace LiteBus.Outbox.Storage.Sqlite.Exceptions;

/// <summary>
///     Thrown when SQLite outbox storage module configuration is invalid.
/// </summary>
public sealed class OutboxSqliteStorageConfigurationException : Exception
{
    /// <summary>
    ///     Creates the exception for an invalid SQLite outbox storage configuration.
    /// </summary>
    /// <param name="message">The message describing the invalid SQLite outbox storage configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public OutboxSqliteStorageConfigurationException(string message)
        : base(message)
    {
    }
}
