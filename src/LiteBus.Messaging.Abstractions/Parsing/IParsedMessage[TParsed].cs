namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Exposes the parsed payload populated by an <see cref="IMessageParser{TMessage, TParsed}" /> for the active mediation scope.
/// </summary>
/// <typeparam name="TParsed">The strongly-typed parsed payload type.</typeparam>
public interface IParsedMessage<out TParsed>
{
    /// <summary>
    ///     Gets the parsed payload for the current mediation.
    /// </summary>
    TParsed Value { get; }
}
