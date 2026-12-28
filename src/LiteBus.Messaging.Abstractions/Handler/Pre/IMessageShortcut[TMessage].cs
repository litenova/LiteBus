using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Answers a message whose work is already applied so the main handler never runs.
/// </summary>
/// <typeparam name="TMessage">The message type this shortcut runs for.</typeparam>
/// <remarks>
///     <para>
///         Shortcuts run after guards and validators and before pre-handlers. An answer reports <see cref="MediationOutcome.Answered" /> and a denial reports <see cref="MediationOutcome.Denied" />, exactly as a guard denial does. Refusals a guard could decide belong to <see cref="IMessageGuard{TMessage}" />, and well-formedness belongs to <see cref="IMessageValidator{TMessage}" />.
///     </para>
///     <para>
///         Use <c>IMessageShortcut&lt;TMessage, TMessageResult&gt;</c> for a message that produces a result, so the compiler checks the value the shortcut supplies. To suppress the reactions to a no-op after the main handler ran, call <see cref="IExecutionContext.SuppressPostHandlers" /> instead.
///     </para>
/// </remarks>
/// <example>
///     Skip a payment that was already applied:
///     <code><![CDATA[
/// public sealed class AppliedPaymentShortcut : IMessageShortcut<PaymentCaptured>
/// {
///     public Task<Shortcut> TryAnswerAsync(PaymentCaptured message, CancellationToken cancellationToken)
///     {
///         return Task.FromResult(_applied.Contains(message.PaymentId)
///             ? Shortcut.Answer(code: "ALREADY_APPLIED")
///             : Shortcut.None);
///     }
/// }
///     ]]></code>
/// </example>
public interface IMessageShortcut<in TMessage> : IMessagePreStageHandler
    where TMessage : notnull
{
    /// <summary>
    ///     Answers the message when its work has already been applied, or denies it when the refusal can only be
    ///     decided at the shortcut stage.
    /// </summary>
    /// <param name="message">The message being mediated.</param>
    /// <param name="cancellationToken">Cancels the shortcut check before completion.</param>
    /// <returns>
    ///     <see cref="Shortcut.Answer" /> when the main handler should be skipped, <see cref="Shortcut.Deny" /> when
    ///     the message is refused, or <see cref="Shortcut.None" /> to let the mediation proceed.
    /// </returns>
    Task<Shortcut> TryAnswerAsync(TMessage message, CancellationToken cancellationToken = default);
}
