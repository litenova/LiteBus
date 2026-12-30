using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Runs after the main handler for <typeparamref name="TMessage" /> and can replace the result or suppress later post-handlers.
/// </summary>
/// <typeparam name="TMessage">The message type this post-handler runs for.</typeparam>
/// <typeparam name="TMessageResult">The result type the message produces.</typeparam>
/// <remarks>
///     A post-handler may replace what the caller receives by writing to
///     <see cref="IExecutionContext.MessageResult" />, and may skip the post-handlers that have not run yet by calling
///     <see cref="IExecutionContext.SuppressPostHandlers" />.
/// </remarks>
/// <example>
///     Append an audit entry after a payment is captured:
///     <code><![CDATA[
/// public sealed class PaymentAuditPostHandler : IMessagePostHandler<CapturePayment, PaymentReceipt>
/// {
///     public Task PostHandleAsync(CapturePayment message, PaymentReceipt? messageResult, CancellationToken cancellationToken)
///     {
///         // Append the audit entry for the captured payment.
///         return Task.CompletedTask;
///     }
/// }
///     ]]></code>
/// </example>
public interface IMessagePostHandler<in TMessage, in TMessageResult> : IMessagePostHandler
    where TMessage : notnull
{
    /// <summary>
    ///     Runs after the main handler has produced a result.
    /// </summary>
    /// <param name="message">The message that was handled.</param>
    /// <param name="messageResult">The result produced by the main handler, when any.</param>
    /// <param name="cancellationToken">Cancels post-handling before completion.</param>
    /// <returns>A task that completes when post-handling finishes.</returns>
    Task PostHandleAsync(TMessage message, TMessageResult? messageResult, CancellationToken cancellationToken = default);
}
