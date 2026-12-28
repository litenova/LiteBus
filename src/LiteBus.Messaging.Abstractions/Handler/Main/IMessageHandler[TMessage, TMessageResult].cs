namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Handles a message of type <typeparamref name="TMessage" /> and returns a <typeparamref name="TMessageResult" />.
/// </summary>
/// <typeparam name="TMessage">The message type this handler runs for.</typeparam>
/// <typeparam name="TMessageResult">The result type this handler returns.</typeparam>
/// <remarks>
///     Asynchronous handlers implement <see cref="IAsyncMessageHandler{TMessage, TMessageResult}" />, which adapts to this contract.
/// </remarks>
/// <example>
///     Quote a price synchronously:
///     <code><![CDATA[
/// public sealed class PriceQuoteHandler : IMessageHandler<PriceQuote, decimal>
/// {
///     public decimal Handle(PriceQuote message) => message.Quantity * message.UnitPrice;
/// }
///     ]]></code>
/// </example>
public interface IMessageHandler<in TMessage, out TMessageResult> : IMessageHandler
    where TMessage : notnull
    where TMessageResult : notnull
{
    /// <summary>
    ///     Handles the message and returns its result.
    /// </summary>
    /// <param name="message">The message to handle.</param>
    /// <returns>The result of handling the message.</returns>
    TMessageResult Handle(TMessage message);
}
