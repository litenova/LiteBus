using System;

namespace LiteBus.Storage.PostgreSql.Exceptions;

/// <summary>
///     Thrown when a PostgreSQL storage operation exceeds its allowed wait time.
/// </summary>
public sealed class PostgreSqlStorageTimeoutException : Exception
{
    /// <summary>
    ///     Creates a <see cref="PostgreSqlStorageTimeoutException" /> with <paramref name="message" />.
    /// </summary>
    /// <param name="message">The timeout error message.</param>
    public PostgreSqlStorageTimeoutException(string message)
        : base(message)
    {
    }
}
