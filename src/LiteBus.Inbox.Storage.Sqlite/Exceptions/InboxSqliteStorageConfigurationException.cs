using System;

namespace LiteBus.Inbox.Storage.Sqlite.Exceptions;

/// <summary>
///     Thrown when SQLite inbox storage module configuration is invalid.
/// </summary>
public sealed class InboxSqliteStorageConfigurationException : Exception
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="InboxSqliteStorageConfigurationException" /> class.
    /// </summary>
    /// <param name="message">The error message.</param>
    public InboxSqliteStorageConfigurationException(string message)
        : base(message)
    {
    }
}
