using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when single-handler mediation finds more than one handler for a message type.
/// </summary>
/// <remarks>
///     Commands expect exactly one handler. The exception message lists the message type and every handler type found.
/// </remarks>
[Serializable]
public class MultipleHandlerFoundException : Exception
{
    /// <summary>
    ///     Creates the exception with the message type and the handler types that were found.
    /// </summary>
    /// <param name="messageType">The type of the message for which multiple handlers were found.</param>
    /// <param name="handlerTypes">The handler implementation types registered for the message.</param>
    public MultipleHandlerFoundException(Type messageType, IReadOnlyList<Type> handlerTypes)
        : base(BuildMessage(messageType, handlerTypes))
    {
        MessageType = messageType;
        HandlerTypes = handlerTypes;
    }

    /// <summary>
    ///     Gets the message type for which multiple handlers were found.
    /// </summary>
    /// <value>The message type for which multiple handlers were found.</value>
    public Type MessageType { get; }

    /// <summary>
    ///     Gets the handler implementation types registered for the message.
    /// </summary>
    /// <value>The handler implementation types registered for the message.</value>
    public IReadOnlyList<Type> HandlerTypes { get; }

    private static string BuildMessage(Type messageType, IReadOnlyList<Type> handlerTypes)
    {
        var handlerNames = handlerTypes.Count == 0
            ? "(none)"
            : string.Join(", ", handlerTypes.Select(t => t.FullName ?? t.Name));

        return
            $"Message type '{messageType.FullName ?? messageType.Name}' has {handlerTypes.Count} handlers registered: {handlerNames}. " +
            "Single-handler mediation requires exactly one handler.";
    }
}
