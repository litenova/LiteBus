using System;

namespace LiteBus.Outbox.Storage.PostgreSql.Exceptions;

/// <summary>
///     Thrown when PostgreSQL outbox storage module configuration is invalid.
/// </summary>
public sealed class OutboxPostgreSqlStorageConfigurationException : Exception
{
    /// <summary>
    ///     Creates the exception with the invalid-configuration message.
    /// </summary>
    /// <param name="message">The message describing the invalid configuration.</param>
    public OutboxPostgreSqlStorageConfigurationException(string message)
        : base(message)
    {
    }
}
