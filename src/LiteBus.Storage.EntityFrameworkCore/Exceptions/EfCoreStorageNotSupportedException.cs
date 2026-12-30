namespace LiteBus.Storage.EntityFrameworkCore.Exceptions;

/// <summary>
///     Thrown when an Entity Framework Core storage helper does not support the current database provider.
/// </summary>
public sealed class EfCoreStorageNotSupportedException : Exception
{
    /// <summary>
    ///     Creates an exception for an EF Core storage helper that does not support the current database provider.
    /// </summary>
    /// <param name="message">Message that describes the unsupported provider operation.</param>
    public EfCoreStorageNotSupportedException(string message)
        : base(message)
    {
    }
}
