using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when no registered handler can process a message type.
/// </summary>
/// <remarks>
///     This happens when the message type is not in the registry, or no handler is registered for it or any of its
///     base types or interfaces.
/// </remarks>
[Serializable]
public sealed class NoHandlerFoundException : Exception
{
    /// <summary>
    ///     Creates the exception for the message type with no handler.
    /// </summary>
    /// <param name="messageType">The type of the message for which no handler was found.</param>
    public NoHandlerFoundException(Type messageType)
        : base(
            $"No handler found for message type '{messageType.FullName ?? messageType.Name}'. " +
            "Register handlers with RegisterFromAssembly or builder.Register<THandler>().")
    {
        MessageType = messageType;
    }

    /// <summary>
    ///     Gets the message type for which no handler was found.
    /// </summary>
    /// <value>The message type for which no handler was found.</value>
    public Type MessageType { get; }
}
