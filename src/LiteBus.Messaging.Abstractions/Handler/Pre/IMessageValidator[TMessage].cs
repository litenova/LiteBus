using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Decides whether a message is well-formed.
/// </summary>
/// <typeparam name="TMessage">The message type this validator runs for.</typeparam>
/// <remarks>
///     <para>
///         Validation runs after guards and before shortcuts. Every validator runs and the stage collects all failures instead of stopping at the first. The outcome is <see cref="MediationOutcome.Invalid" />, separate from <see cref="MediationOutcome.Denied" />.
///     </para>
///     <para>
///         The caller receives what an <c>IMessageRefusalMapper&lt;TMessage, TMessageResult&gt;</c> supplies, or <see cref="LiteBusMessageInvalidException" /> when none is registered.
///     </para>
/// </remarks>
/// <example>
///     Reject a capture with a non-positive amount:
///     <code><![CDATA[
/// public sealed class CapturePaymentValidator : IMessageValidator<CapturePayment>
/// {
///     public Task<Validity> ValidateAsync(CapturePayment message, CancellationToken cancellationToken)
///     {
///         return Task.FromResult(message.Amount > 0m
///             ? Validity.Valid
///             : Validity.Invalid([new ValidationFailure("Amount must be positive.", nameof(message.Amount))])));
///     }
/// }
///     ]]></code>
/// </example>
public interface IMessageValidator<in TMessage> : IMessagePreStageHandler
    where TMessage : notnull
{
    /// <summary>
    ///     Decides whether the message is well-formed.
    /// </summary>
    /// <param name="message">The message being mediated.</param>
    /// <param name="cancellationToken">Cancels validation before completion.</param>
    /// <returns>
    ///     <see cref="Validity.Valid" /> when nothing is wrong, otherwise a validity carrying every failure this
    ///     validator found.
    /// </returns>
    Task<Validity> ValidateAsync(TMessage message, CancellationToken cancellationToken = default);
}
