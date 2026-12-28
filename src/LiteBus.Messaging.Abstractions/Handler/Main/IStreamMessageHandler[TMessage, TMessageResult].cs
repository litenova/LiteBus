using System.Collections.Generic;
using System.Threading;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Streams <typeparamref name="TMessageResult" /> results for a message of type <typeparamref name="TMessage" />.
/// </summary>
/// <typeparam name="TMessage">The message type this handler runs for.</typeparam>
/// <typeparam name="TMessageResult">The result type this handler streams.</typeparam>
/// <remarks>
///     Each item is yielded as handling produces it. Callers consume the sequence with async enumeration and stop by cancelling the token.
/// </remarks>
/// <example>
///     Stream the lines of an order:
///     <code><![CDATA[
/// public sealed class OrderLinesHandler : IStreamMessageHandler<GetOrderLines, OrderLine>
/// {
///     public async IAsyncEnumerable<OrderLine> StreamAsync(GetOrderLines message, CancellationToken cancellationToken)
///     {
///         await Task.Yield();
///         cancellationToken.ThrowIfCancellationRequested();
///         yield return new OrderLine(message.OrderId, 1);
///     }
/// }
///     ]]></code>
/// </example>
public interface IStreamMessageHandler<in TMessage, out TMessageResult> : IMessageHandler<TMessage, IAsyncEnumerable<TMessageResult>> where TMessage : notnull
{
    /// <summary>
    ///     Delegates the synchronous Handle call to StreamAsync with the ambient cancellation token.
    /// </summary>
    /// <param name="message">The message to handle.</param>
    /// <returns>The async stream from StreamAsync.</returns>
    IAsyncEnumerable<TMessageResult> IMessageHandler<TMessage, IAsyncEnumerable<TMessageResult>>.Handle(TMessage message)
    {
        return StreamAsync(message, AmbientExecutionContext.GetCurrentOrDefault()?.CancellationToken ?? CancellationToken.None);
    }

    /// <summary>
    ///     Streams results for the message as handling produces each item.
    /// </summary>
    /// <param name="message">The message to handle.</param>
    /// <param name="cancellationToken">Cancels streaming before enumeration completes.</param>
    /// <returns>An async stream that yields each result as handling produces it.</returns>
    /// <remarks>
    ///     Enumeration drives handling. Disposing the enumerator or cancelling the token stops the stream.
    /// </remarks>
    IAsyncEnumerable<TMessageResult> StreamAsync(TMessage message, CancellationToken cancellationToken = default);
}
