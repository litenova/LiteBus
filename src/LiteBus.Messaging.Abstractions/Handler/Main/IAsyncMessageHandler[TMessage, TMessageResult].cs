using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Handles <typeparamref name="TMessage" /> asynchronously and produces a <typeparamref name="TMessageResult" />.
/// </summary>
/// <typeparam name="TMessage">The message type this handler runs for.</typeparam>
/// <typeparam name="TMessageResult">The result type this handler produces.</typeparam>
/// <remarks>
///     The synchronous <c>Handle</c> bridge delegates to <c>HandleAsync</c> with the token from the ambient execution context.
/// </remarks>
/// <example>
///     Capture a payment and return its receipt:
///     <code><![CDATA[
/// public sealed class CapturePaymentHandler : IAsyncMessageHandler<CapturePayment, PaymentReceipt>
/// {
///     public async Task<PaymentReceipt> HandleAsync(CapturePayment message, CancellationToken cancellationToken)
///     {
///         await Task.Delay(0, cancellationToken).ConfigureAwait(false);
///         return new PaymentReceipt(message.PaymentId);
///     }
/// }
///     ]]></code>
/// </example>
public interface IAsyncMessageHandler<in TMessage, TMessageResult> : IMessageHandler<TMessage, Task<TMessageResult>> where TMessage : notnull
{
    /// <summary>
    ///     Delegates the synchronous Handle call to HandleAsync with the ambient cancellation token.
    /// </summary>
    /// <param name="message">The message to handle.</param>
    /// <returns>The task from HandleAsync, yielding the handler result on completion.</returns>
    /// <remarks>
    ///     The token comes from the current ambient execution context, or <c>CancellationToken.None</c> when no ambient context exists.
    /// </remarks>
    Task<TMessageResult> IMessageHandler<TMessage, Task<TMessageResult>>.Handle(TMessage message)
    {
        return HandleAsync(message, AmbientExecutionContext.GetCurrentOrDefault()?.CancellationToken ?? CancellationToken.None);
    }

    /// <summary>
    ///     Handles the message asynchronously and produces the result.
    /// </summary>
    /// <param name="message">The message to handle.</param>
    /// <param name="cancellationToken">Cancels handling before the handler completes.</param>
    /// <returns>A task that completes with the result produced by the handler.</returns>
    Task<TMessageResult> HandleAsync(TMessage message, CancellationToken cancellationToken = default);
}
