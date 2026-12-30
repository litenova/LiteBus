using System;

namespace LiteBus.Runtime.Abstractions.Exceptions;

/// <summary>
///     Thrown when a required LiteBus service cannot be resolved from the dependency injection container.
/// </summary>
public sealed class LiteBusDependencyResolutionException : Exception
{
    /// <summary>
    ///     Creates the exception thrown when no registration resolves <paramref name="serviceType" />.
    /// </summary>
    /// <param name="serviceType">The service type that has no registration.</param>
    /// <exception cref="ArgumentNullException"><paramref name="serviceType" /> is <see langword="null" />.</exception>
    public LiteBusDependencyResolutionException(Type serviceType)
        : base(BuildMessage(serviceType))
    {
        ServiceType = serviceType;
    }

    /// <summary>
    ///     Service type that has no registration in the container.
    /// </summary>
    /// <value>The type that resolution failed for because no registration exists.</value>
    public Type ServiceType { get; }

    private static string BuildMessage(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);

        return $"Service of type '{serviceType.FullName ?? serviceType.Name}' is not registered.";
    }
}
