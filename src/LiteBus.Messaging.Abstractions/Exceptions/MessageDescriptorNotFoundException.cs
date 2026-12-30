using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when a message descriptor cannot be resolved after optional on-the-spot registration.
/// </summary>
[Serializable]
public sealed class MessageDescriptorNotFoundException : Exception
{
    /// <summary>
    ///     Creates the exception for a message type with no resolvable descriptor.
    /// </summary>
    /// <param name="messageType">The message type being mediated.</param>
    /// <param name="resolveStrategyType">The resolve strategy type used for descriptor lookup.</param>
    /// <param name="registerPlainMessagesOnSpot">Whether plain messages were registered on the spot.</param>
    /// <param name="registeredMessageCount">The number of message descriptors in the registry.</param>
    public MessageDescriptorNotFoundException(Type messageType,
                                              Type resolveStrategyType,
                                              bool registerPlainMessagesOnSpot,
                                              int registeredMessageCount)
        : base(
            $"No descriptor found for message type '{messageType.FullName ?? messageType.Name}' using resolve strategy '{resolveStrategyType.FullName ?? resolveStrategyType.Name}'. RegisterPlainMessagesOnSpot: {registerPlainMessagesOnSpot}. Registered message count: {registeredMessageCount}.")
    {
        MessageType = messageType;
        ResolveStrategyType = resolveStrategyType;
        RegisterPlainMessagesOnSpot = registerPlainMessagesOnSpot;
        RegisteredMessageCount = registeredMessageCount;
    }

    /// <summary>
    ///     Gets the message type being mediated.
    /// </summary>
    /// <value>The message type being mediated.</value>
    public Type MessageType { get; }

    /// <summary>
    ///     Gets the resolve strategy type used for descriptor lookup.
    /// </summary>
    /// <value>The resolve strategy type used for descriptor lookup.</value>
    public Type ResolveStrategyType { get; }

    /// <summary>
    ///     Gets a value indicating whether plain messages were registered on the spot.
    /// </summary>
    /// <value><see langword="true" /> when plain messages were registered on the spot; otherwise, <see langword="false" />.</value>
    public bool RegisterPlainMessagesOnSpot { get; }

    /// <summary>
    ///     Gets the number of registered message descriptors.
    /// </summary>
    /// <value>The number of message descriptors in the registry when the lookup failed.</value>
    public int RegisteredMessageCount { get; }
}
