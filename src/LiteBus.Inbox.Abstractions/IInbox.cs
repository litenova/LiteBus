using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Inbox.Abstractions;

/// <summary>
///     Accepts messages into storage for later execution by an inbox processor.
/// </summary>
/// <remarks>
///     <para>
///         Use this API when the current caller should receive an acceptance receipt instead of waiting for a handler
///         to run. <see cref="AcceptAsync{TMessage}(InboxAcceptItem{TMessage}, CancellationToken)" /> records an inbox
///         envelope and returns after the backing store accepts it. The receipt confirms store acceptance only; the
///         handler runs later.
///     </para>
///     <para>
///         Register each stored message type in <see cref="LiteBus.Messaging.Abstractions.IMessageContractRegistry" />
///         with a stable name and version, or apply
///         <see cref="LiteBus.Messaging.Abstractions.MessageContractAttribute" /> and scan the assembly during module
///         configuration. Closed generic types are supported when each closed shape is registered. Open generic
///         contract definitions are rejected because the persisted payload must map back to one concrete CLR type.
///         Delayed execution is expressed through <see cref="InboxAcceptMetadata.Visibility" /> on the acceptance
///         item; there is no separate scheduler interface on the writer surface.
///     </para>
/// </remarks>
/// <example>
///     Accept a payment command for later execution by an inbox processor:
///     <code>
///         var receipt = await inbox.AcceptAsync(new ChargePayment(paymentId, amount), cancellationToken);
///     </code>
/// </example>
public interface IInbox
{
    /// <summary>
    ///     Accepts a message for later execution by an inbox processor.
    /// </summary>
    /// <typeparam name="TMessage">
    ///     The compile-time message type. <c>item.Message.GetType()</c> is always used for contract lookup.
    /// </typeparam>
    /// <param name="item">The message payload and per-message acceptance metadata.</param>
    /// <param name="cancellationToken">Cancels serialization or the store write before acceptance completes.</param>
    /// <returns>
    ///     A receipt containing the message id, contract reference, acceptance time, trace metadata, and tenant scope.
    /// </returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="item" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.DurableMessaging.IdempotencyConflictException">
    ///     The message identifier already exists for another tenant, or the submission conflicts under strict conflict
    ///     mode.
    /// </exception>
    Task<InboxReceipt<TMessage>> AcceptAsync<TMessage>(
        InboxAcceptItem<TMessage> item,
        CancellationToken cancellationToken = default)
        where TMessage : notnull;

    /// <summary>
    ///     Accepts a message for later execution using default acceptance metadata.
    /// </summary>
    /// <typeparam name="TMessage">
    ///     The compile-time message type. <c>message.GetType()</c> is always used for contract lookup.
    /// </typeparam>
    /// <param name="message">The message instance to accept.</param>
    /// <param name="cancellationToken">Cancels serialization or the store write before acceptance completes.</param>
    /// <returns>
    ///     A receipt containing the message id, contract reference, acceptance time, trace metadata, and tenant scope.
    /// </returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.DurableMessaging.IdempotencyConflictException">
    ///     The message identifier already exists for another tenant, or the submission conflicts under strict conflict
    ///     mode.
    /// </exception>
    Task<InboxReceipt<TMessage>> AcceptAsync<TMessage>(
        TMessage message,
        CancellationToken cancellationToken = default)
        where TMessage : notnull
        => AcceptAsync(InboxAcceptItem<TMessage>.From(message), cancellationToken);

    /// <summary>
    ///     Accepts one message for later execution when the runtime type is resolved from the item payload.
    /// </summary>
    /// <param name="item">The message payload and per-message acceptance metadata.</param>
    /// <param name="cancellationToken">Cancels serialization or the store write before acceptance completes.</param>
    /// <returns>
    ///     A receipt containing the message id, contract reference, acceptance time, trace metadata, and tenant scope.
    /// </returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="item" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.DurableMessaging.IdempotencyConflictException">
    ///     The message identifier already exists for another tenant, or the submission conflicts under strict conflict
    ///     mode.
    /// </exception>
    Task<InboxReceipt> AcceptAsync(
        InboxAcceptItem item,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Accepts multiple messages for later execution in one store round trip.
    /// </summary>
    /// <param name="items">The message payloads and per-message acceptance metadata to store.</param>
    /// <param name="cancellationToken">Cancels serialization or the store write before acceptance completes.</param>
    /// <returns>
    ///     Receipts containing message ids, contract references, acceptance times, trace metadata, and tenant scopes in
    ///     the same order as <paramref name="items" />.
    /// </returns>
    /// <exception cref="System.ArgumentNullException"><paramref name="items" /> is <see langword="null" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.DurableMessaging.IdempotencyConflictException">
    ///     A message identifier already exists for another tenant, or a submission conflicts under strict conflict
    ///     mode.
    /// </exception>
    Task<IReadOnlyList<InboxReceipt>> AcceptBatchAsync(
        IReadOnlyList<InboxAcceptItem> items,
        CancellationToken cancellationToken = default);
}
