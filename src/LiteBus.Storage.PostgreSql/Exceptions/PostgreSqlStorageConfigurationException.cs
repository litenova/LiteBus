using System;

namespace LiteBus.Storage.PostgreSql.Exceptions;

/// <summary>
///     Thrown when PostgreSQL storage configuration or embedded SQL resources are invalid.
/// </summary>
public sealed class PostgreSqlStorageConfigurationException : Exception
{
    /// <summary>
    ///     Creates a <see cref="PostgreSqlStorageConfigurationException" /> with <paramref name="message" />.
    /// </summary>
    /// <param name="message">The configuration error message.</param>
    public PostgreSqlStorageConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates a <see cref="PostgreSqlStorageConfigurationException" /> with <paramref name="message" />
    ///     wrapping <paramref name="innerException" />.
    /// </summary>
    /// <param name="message">The configuration error message.</param>
    /// <param name="innerException">The exception that caused this configuration error.</param>
    public PostgreSqlStorageConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
