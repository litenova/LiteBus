using System;

namespace LiteBus.Messaging.Exceptions;

/// <summary>
///     Reports a required service type that could not be resolved from the application container.
/// </summary>
[Serializable]
public class NotResolvedException : Exception
{
    /// <summary>
    ///     Creates an exception naming a service type that could not be resolved from the application container.
    /// </summary>
    /// <param name="type">The service type that could not be resolved; must not be <see langword="null" />.</param>
    public NotResolvedException(Type type) : base($"The type of '{type.Name}' could not be resolved")
    {
    }
}
