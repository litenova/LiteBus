using System;

namespace LiteBus.Inbox.Storage.PostgreSql.Exceptions;

/// <summary>
///     Thrown when PostgreSQL inbox storage module configuration is invalid.
/// </summary>
public sealed class InboxPostgreSqlStorageConfigurationException : Exception
{
    /// <summary>
    ///     Creates the exception with the invalid-configuration message.
    /// </summary>
    /// <param name="message">The message describing the invalid configuration.</param>
    public InboxPostgreSqlStorageConfigurationException(string message)
        : base(message)
    {
    }
}
