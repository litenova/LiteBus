using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Answers a result-producing message from a shortcut so the main handler never runs.
/// </summary>
/// <typeparam name="TMessage">The message type this shortcut runs for.</typeparam>
/// <typeparam name="TMessageResult">The result type the message produces, supplied by the answer.</typeparam>
/// <remarks>
///     <para>
///         Answering supplies the result the caller receives, typed over <typeparamref name="TMessageResult" /> so the compiler checks the value. A shortcut may also deny when the refusal can only be decided at the shortcut stage, such as an idempotency claim. Anything a guard could decide belongs to a guard. For a result-producing message use this typed contract; the untyped contract also compiles and analyzer rule <c>LB1019</c> reports it.
///     </para>
/// </remarks>
/// <example>
///     Answer a capture from cache:
///     <code><![CDATA[
/// public sealed class CachedPaymentShortcut : IMessageShortcut<CapturePayment, PaymentReceipt>
/// {
///     public Task<Shortcut<PaymentReceipt>> TryAnswerAsync(CapturePayment message, CancellationToken cancellationToken)
///     {
///         var receipt = _cache.Find(message.PaymentId);
///         return Task.FromResult(receipt is null
///             ? Shortcut<PaymentReceipt>.None
///             : Shortcut<PaymentReceipt>.Answer(receipt, code: "CACHE_HIT"));
///     }
/// }
///     ]]></code>
/// </example>
public interface IMessageShortcut<in TMessage, TMessageResult> : IMessagePreStageHandler
    where TMessage : notnull
{
    /// <summary>
    ///     Answers the message when its result is already known, or denies it when the refusal can only be decided at
    ///     the shortcut stage.
    /// </summary>
    /// <param name="message">The message being mediated.</param>
    /// <param name="cancellationToken">Cancels the shortcut check before completion.</param>
    /// <returns>
    ///     <see cref="Shortcut{TMessageResult}.Answer" /> carrying the result the caller receives,
    ///     <see cref="Shortcut{TMessageResult}.Deny" /> when the message is refused, or
    ///     <see cref="Shortcut{TMessageResult}.None" /> to let the mediation proceed.
    /// </returns>
    Task<Shortcut<TMessageResult>> TryAnswerAsync(TMessage message, CancellationToken cancellationToken = default);
}
