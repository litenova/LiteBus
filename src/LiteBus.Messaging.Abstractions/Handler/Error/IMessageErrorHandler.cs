using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Handles unhandled faults from the mediation pipeline through the untyped entry point the pipeline
///     dispatches to.
/// </summary>
/// <remarks>
///     Implement <see cref="IMessageErrorHandler{TMessage,TMessageResult}" /> to name the message type; it
///     supplies this member through a default implementation. The message registry discovers implementing types
///     as error handlers.
/// </remarks>
/// <example>
///     Record an unhandled fault from mediation:
///     <code>
///         public Task HandleErrorAsync(MessageErrorContext context, CancellationToken cancellationToken)
///         {
///             return failureSink.RecordAsync(context, cancellationToken);
///         }
///     </code>
/// </example>
public interface IMessageErrorHandler
{
    /// <summary>
    ///     Handles an unhandled fault from the mediation pipeline.
    /// </summary>
    /// <param name="context">The message, exception, and optional result observed when the fault occurred.</param>
    /// <param name="cancellationToken">Cancels error handling before the handler completes.</param>
    /// <returns>A task that completes when the handler finishes handling the fault.</returns>
    Task HandleErrorAsync(MessageErrorContext context, CancellationToken cancellationToken);
}
