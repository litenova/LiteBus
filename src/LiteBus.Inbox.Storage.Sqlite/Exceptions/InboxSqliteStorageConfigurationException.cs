using System;

namespace LiteBus.Inbox.Storage.Sqlite.Exceptions;

/// <summary>
///     Thrown when SQLite inbox storage module configuration is invalid.
/// </summary>
public sealed class InboxSqliteStorageConfigurationException : Exception
{
    /// <summary>
    ///     Creates the exception for an invalid SQLite inbox storage configuration.
    /// </summary>
    /// <param name="message">The message describing the invalid SQLite inbox storage configuration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public InboxSqliteStorageConfigurationException(string message)
        : base(message)
    {
    }
}
