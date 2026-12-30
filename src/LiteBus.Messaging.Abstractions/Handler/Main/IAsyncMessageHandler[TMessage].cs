using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Handles <typeparamref name="TMessage" /> asynchronously without producing a result.
/// </summary>
/// <typeparam name="TMessage">The message type this handler runs for.</typeparam>
/// <remarks>
///     Implementations signal completion by completing the returned task.
/// </remarks>
/// <example>
///     Record a captured payment without returning a result:
///     <code><![CDATA[
/// public sealed class PaymentCapturedHandler : IAsyncMessageHandler<PaymentCaptured>
/// {
///     public Task HandleAsync(PaymentCaptured message, CancellationToken cancellationToken)
///     {
///         // Record the captured payment.
///         return Task.CompletedTask;
///     }
/// }
///     ]]></code>
/// </example>
public interface IAsyncMessageHandler<in TMessage> : IMessageHandler<TMessage, Task> where TMessage : notnull
{
    /// <summary>
    ///     Delegates the synchronous Handle call to HandleAsync with the ambient cancellation token.
    /// </summary>
    /// <param name="message">The message to handle.</param>
    /// <returns>The task from HandleAsync, completing when handling finishes.</returns>
    /// <remarks>
    ///     The token comes from the current ambient execution context, or <c>CancellationToken.None</c> when no ambient context exists.
    /// </remarks>
    Task IMessageHandler<TMessage, Task>.Handle(TMessage message)
    {
        return HandleAsync(message, AmbientExecutionContext.GetCurrentOrDefault()?.CancellationToken ?? CancellationToken.None);
    }

    /// <summary>
    ///     Handles the message asynchronously.
    /// </summary>
    /// <param name="message">The message to handle.</param>
    /// <param name="cancellationToken">Cancels handling before the handler completes.</param>
    /// <returns>A task that completes when handling finishes.</returns>
    Task HandleAsync(TMessage message, CancellationToken cancellationToken = default);
}
