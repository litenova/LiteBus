using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Prepares the message before the main handler runs.
/// </summary>
/// <typeparam name="TMessage">The message type this pre-handler runs for.</typeparam>
/// <remarks>
///     <para>
///         This stage runs after guards, validators, and shortcuts, so a pre-handler only sees a message that every guard
///         allowed, every validator accepted, and no shortcut answered. Returning cannot stop the pipeline.
///         Throwing stops the pipeline and routes to error handlers.
///     </para>
/// </remarks>
/// <example>
///     Trace a payment before the main handler runs:
///     <code><![CDATA[
/// public sealed class PaymentTracePreHandler : IMessagePreHandler<CapturePayment>
/// {
///     public Task PreHandleAsync(CapturePayment message, CancellationToken cancellationToken)
///     {
///         // Start the trace for the payment capture.
///         return Task.CompletedTask;
///     }
/// }
///     ]]></code>
/// </example>
public interface IMessagePreHandler<in TMessage> : IMessagePreStageHandler
    where TMessage : notnull
{
    /// <summary>
    ///     Runs before the main handler.
    /// </summary>
    /// <param name="message">The message being mediated.</param>
    /// <param name="cancellationToken">Cancels preparation before completion.</param>
    /// <returns>A task that completes when preparation finishes.</returns>
    Task PreHandleAsync(TMessage message, CancellationToken cancellationToken = default);
}
