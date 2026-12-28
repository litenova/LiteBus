using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Handles errors thrown while mediating <typeparamref name="TMessage" />.
/// </summary>
/// <typeparam name="TMessage">The message type this error handler runs for.</typeparam>
/// <typeparam name="TMessageResult">The result type the message produces.</typeparam>
/// <remarks>
///     Setting the outcome to <see cref="MessageErrorOutcome.Handled" /> suppresses the original exception and
///     returns the handled result to the caller. Leaving the outcome as
///     <see cref="MessageErrorOutcome.Unhandled" /> rethrows the original exception after every error handler has run.
/// </remarks>
/// <example>
///     Suppress a failed payment capture by returning a handled result:
///     <code><![CDATA[
/// public sealed class PaymentCaptureErrorHandler : IMessageErrorHandler<CapturePayment, PaymentReceipt>
/// {
///     public Task HandleErrorAsync(MessageErrorContext<CapturePayment, PaymentReceipt> context, CancellationToken cancellationToken)
///     {
///         context.Outcome = MessageErrorOutcome.Handled;
///         context.HandledResult = new PaymentReceipt(context.Message.PaymentId, Failed: true);
///         return Task.CompletedTask;
///     }
/// }
///     ]]></code>
/// </example>
public interface IMessageErrorHandler<TMessage, TMessageResult> : IMessageErrorHandler where TMessage : notnull
{
    /// <summary>
    ///     Adapts the untyped runtime context to the typed context while preserving shared outcome state.
    /// </summary>
    /// <param name="context">The message, exception, and optional result observed when the error occurred.</param>
    /// <param name="cancellationToken">Cancels error handling before completion.</param>
    /// <returns>A task that completes when error handling finishes.</returns>
    Task IMessageErrorHandler.HandleErrorAsync(MessageErrorContext context, CancellationToken cancellationToken)
    {
        return HandleErrorAsync(context.AsTyped<TMessage, TMessageResult>(), cancellationToken);
    }

    /// <summary>
    ///     Handles an error thrown while mediating the message.
    /// </summary>
    /// <param name="context">The typed error context whose outcome state is shared with the mediation pipeline.</param>
    /// <param name="cancellationToken">Cancels error handling before completion.</param>
    /// <returns>A task that completes when error handling finishes.</returns>
    Task HandleErrorAsync(
        MessageErrorContext<TMessage, TMessageResult> context,
        CancellationToken cancellationToken = default);
}
