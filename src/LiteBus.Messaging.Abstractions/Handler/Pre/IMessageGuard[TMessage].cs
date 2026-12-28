using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Decides whether a message is permitted to proceed.
/// </summary>
/// <typeparam name="TMessage">The message type this guard runs for.</typeparam>
/// <remarks>
///     <para>
///         Guards run before validators and shortcuts, and the stage stops at the first denial. A denial carries no result. Register an
///         <c>IMessageRefusalMapper&lt;TMessage, TMessageResult&gt;</c> to return a failed result instead of raising
///         <see cref="LiteBusMessageDeniedException" />.
///     </para>
/// </remarks>
/// <example>
///     Deny payments above a limit:
///     <code><![CDATA[
/// public sealed class PaymentLimitGuard : IMessageGuard<CapturePayment>
/// {
///     public Task<Verdict> DecideAsync(CapturePayment message, CancellationToken cancellationToken)
///     {
///         return Task.FromResult(message.Amount <= 1000m
///             ? Verdict.Allow
///             : Verdict.Deny("Payments above the limit need a second approver.", code: "SECOND_APPROVER"));
///     }
/// }
///     ]]></code>
/// </example>
public interface IMessageGuard<in TMessage> : IMessagePreStageHandler
    where TMessage : notnull
{
    /// <summary>
    ///     Decides whether the message is permitted to proceed.
    /// </summary>
    /// <param name="message">The message being mediated.</param>
    /// <param name="cancellationToken">Cancels the decision before completion.</param>
    /// <returns>The verdict that allows or denies the message.</returns>
    Task<Verdict> DecideAsync(TMessage message, CancellationToken cancellationToken = default);
}
