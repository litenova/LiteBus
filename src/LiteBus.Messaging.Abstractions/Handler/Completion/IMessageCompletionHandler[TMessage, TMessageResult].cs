using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Runs at the end of every mediation of <typeparamref name="TMessage" />, with the result typed as
///     <typeparamref name="TMessageResult" />.
/// </summary>
/// <typeparam name="TMessage">The message type this completion handler observes.</typeparam>
/// <typeparam name="TMessageResult">The result type produced by mediation of <typeparamref name="TMessage" />.</typeparam>
/// <remarks>
///     The handler runs once for every mediation of the message, on every path. The result is present only on the paths
///     where the pipeline produced one, which the context reports through
///     <see cref="MessageCompletionContext{TMessage,TMessageResult}.HasResult" />.
/// </remarks>
/// <example>
///     Record the outcome and order of a charge:
///     <code>
///         public Task HandleCompletionAsync(MessageCompletionContext&lt;ChargePaymentCommand, PaymentReceipt&gt; context, CancellationToken cancellationToken)
///         {
///             return auditSink.RecordChargeAsync(context.Message.OrderId, context.Outcome, cancellationToken);
///         }
///     </code>
/// </example>
public interface IMessageCompletionHandler<TMessage, TMessageResult> : IMessageCompletionHandler
    where TMessage : notnull
{
    /// <summary>
    ///     Observes the end of a mediation of <typeparamref name="TMessage" />.
    /// </summary>
    /// <param name="context">The typed completion context observed at the end of mediation.</param>
    /// <param name="cancellationToken">
    ///     Always <see cref="CancellationToken.None" />. The completion stage is not cancellable, so a handler
    ///     that needs a deadline applies its own.
    /// </param>
    /// <returns>A task that completes when the handler finishes observing the mediation outcome.</returns>
    Task HandleCompletionAsync(
        MessageCompletionContext<TMessage, TMessageResult> context,
        CancellationToken cancellationToken);
}
