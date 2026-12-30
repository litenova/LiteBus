using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Matches a message type to its registered descriptor in a message reader.
/// </summary>
/// <remarks>
///     Implementations choose the matching rule, such as an exact type match first and then the most
///     derived assignable type. The result decides which handlers run for the message.
/// </remarks>
public interface IMessageResolveStrategy
{
    /// <summary>
    ///     Finds the descriptor for <paramref name="messageType" /> in <paramref name="messageReader" />.
    /// </summary>
    /// <param name="messageType">CLR type of the message to resolve.</param>
    /// <param name="messageReader">Registry read surface to search.</param>
    /// <returns>
    ///     The matching descriptor, or <see langword="null" /> when no registered type matches.
    /// </returns>
    IMessageDescriptor? Find(Type messageType, IMessageReader messageReader);
}
