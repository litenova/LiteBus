namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Declares the pipeline concurrency holds required for messages of type <typeparamref name="TMessage" />.
/// </summary>
/// <typeparam name="TMessage">The message type this definition describes.</typeparam>
public interface IHoldDefinition<TMessage> : IMessageDefinition<TMessage, HoldDeclaration>
    where TMessage : notnull
{
    /// <summary>
    ///     Gets the hold declaration for the message.
    /// </summary>
    HoldDeclaration Hold { get; }

    /// <inheritdoc />
    HoldDeclaration IMessageDefinition<TMessage, HoldDeclaration>.Value => Hold;
}
