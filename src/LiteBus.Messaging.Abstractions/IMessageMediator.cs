using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Routes messages to their registered handlers and runs the LiteBus mediation pipeline.
/// </summary>
/// <remarks>
///     <para>
///         For each message, the pipeline runs guards, validators, shortcuts, pre-handlers, context loaders,
///         the main handler, post-handlers, error handlers on unhandled faults, and completion handlers.
///     </para>
///     <para>
///         Semantic axis mediators (<c>ICommandMediator</c>, <c>IQueryMediator</c>, <c>IEventMediator</c>) wrap
///         <see cref="Mediate{TMessage, TMessageResult}" /> with axis-specific strategies. Callers mediating plain or
///         custom messages directly use <see cref="MediateAsync(object, MessageMediationSettings?, CancellationToken)" />,
///         <see cref="TryMediateAsync(object, MessageMediationSettings?, CancellationToken)" />,
///         <see cref="StreamAsync{TMessageResult}" />, and <see cref="EvaluateAsync" /> without constructing a
///         <see cref="MessageMediationRequest{TMessage, TMessageResult}" />.
///     </para>
/// </remarks>
/// <example>
///     Send a command and charge a payment through direct mediation:
///     <code>
///         await mediator.MediateAsync(new PlaceOrderCommand(orderId, total));
///         var receipt = await mediator.MediateAsync(new ChargePaymentCommand(orderId, total));
///     </code>
/// </example>
public interface IMessageMediator
{
    /// <summary>
    ///     Mediates <paramref name="message" /> using the resolve and mediation strategies specified in
    ///     <paramref name="request" />.
    /// </summary>
    /// <typeparam name="TMessage">The message type to mediate.</typeparam>
    /// <typeparam name="TMessageResult">The result type returned by the mediation strategy.</typeparam>
    /// <param name="message">The message instance to mediate.</param>
    /// <param name="request">The strategy, routing, context items, and identity settings for this mediation.</param>
    /// <param name="cancellationToken">Cancels execution before the handler completes.</param>
    /// <returns>The value returned by the configured <see cref="IMessageMediationStrategy{TMessage, TMessageResult}" />.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="message" /> or <paramref name="request" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">
    ///     More than one main handler matches a single-handler strategy.
    /// </exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the message and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    TMessageResult Mediate<TMessage, TMessageResult>(
        TMessage message,
        MessageMediationRequest<TMessage, TMessageResult> request,
        CancellationToken cancellationToken = default)
        where TMessage : notnull;

    /// <summary>
    ///     Mediates <paramref name="message" /> asynchronously through a single registered handler.
    /// </summary>
    /// <param name="message">The message instance to mediate.</param>
    /// <param name="messageMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels execution before the handler completes.</param>
    /// <returns>A task that completes when the mediation pipeline finishes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the message and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <exception cref="NotSupportedException">The default implementation is not overridden by this mediator.</exception>
    /// <remarks>
    ///     When <paramref name="message" /> implements a single <see cref="IProducesResult{TMessageResult}" /> contract,
    ///     its result-producing pipeline runs and the result is discarded.
    /// </remarks>
    Task MediateAsync(
        object message,
        MessageMediationSettings? messageMediationSettings = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            $"{GetType().FullName} does not implement direct asynchronous mediation. Use the default LiteBus MessageMediator or override {nameof(MediateAsync)}.");

    /// <summary>
    ///     Mediates a result-producing <paramref name="message" /> asynchronously through a single registered handler
    ///     and returns its result.
    /// </summary>
    /// <typeparam name="TMessageResult">The result type produced by the message handler.</typeparam>
    /// <param name="message">The message instance to mediate.</param>
    /// <param name="messageMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels execution before the handler completes.</param>
    /// <returns>A task containing the result produced by the handler or an answering shortcut.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the message and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <exception cref="NotSupportedException">The default implementation is not overridden by this mediator.</exception>
    Task<TMessageResult> MediateAsync<TMessageResult>(
        IProducesResult<TMessageResult> message,
        MessageMediationSettings? messageMediationSettings = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            $"{GetType().FullName} does not implement direct asynchronous mediation. Use the default LiteBus MessageMediator or override {nameof(MediateAsync)}.");

    /// <summary>
    ///     Mediates <paramref name="message" /> asynchronously through a single registered handler and returns a
    ///     <see cref="MediationResult" /> instead of throwing on refusals.
    /// </summary>
    /// <param name="message">The message instance to mediate.</param>
    /// <param name="messageMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels execution before the handler completes.</param>
    /// <returns>The mediation outcome, carrying the refusal reason, code, and validation failures when refused.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <exception cref="NotSupportedException">The default implementation is not overridden by this mediator.</exception>
    Task<MediationResult> TryMediateAsync(
        object message,
        MessageMediationSettings? messageMediationSettings = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            $"{GetType().FullName} does not implement direct asynchronous mediation. Use the default LiteBus MessageMediator or override {nameof(TryMediateAsync)}.");

    /// <summary>
    ///     Mediates a result-producing <paramref name="message" /> asynchronously through a single registered handler
    ///     and returns a <see cref="MediationResult{TMessageResult}" /> instead of throwing on refusals.
    /// </summary>
    /// <typeparam name="TMessageResult">The result type produced by the message handler.</typeparam>
    /// <param name="message">The message instance to mediate.</param>
    /// <param name="messageMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels execution before the handler completes.</param>
    /// <returns>The mediation outcome with the produced value on success, or the refusal details when refused.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <exception cref="NotSupportedException">The default implementation is not overridden by this mediator.</exception>
    Task<MediationResult<TMessageResult>> TryMediateAsync<TMessageResult>(
        IProducesResult<TMessageResult> message,
        MessageMediationSettings? messageMediationSettings = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            $"{GetType().FullName} does not implement direct asynchronous mediation. Use the default LiteBus MessageMediator or override {nameof(TryMediateAsync)}.");

    /// <summary>
    ///     Streams results for <paramref name="message" /> through a single registered stream handler.
    /// </summary>
    /// <typeparam name="TMessageResult">The element type yielded by the stream handler.</typeparam>
    /// <param name="message">The streaming message instance to mediate.</param>
    /// <param name="messageMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels stream enumeration.</param>
    /// <returns>A single-enumeration <see cref="IAsyncEnumerable{T}" /> that keeps the dispatch scope alive until disposed.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered stream handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one stream handler matches <paramref name="message" />.</exception>
    /// <exception cref="NotSupportedException">This mediator does not override the default streaming implementation.</exception>
    /// <remarks>
    ///     The returned sequence may be enumerated only once; a second <c>GetAsyncEnumerator</c> call throws
    ///     <see cref="InvalidOperationException" />. The dispatch scope is created lazily on first resolution and
    ///     disposed when enumeration ends or the enumerator is disposed.
    /// </remarks>
    IAsyncEnumerable<TMessageResult> StreamAsync<TMessageResult>(
        IStreamMessage<TMessageResult> message,
        MessageMediationSettings? messageMediationSettings = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            $"{GetType().FullName} does not implement direct streaming mediation. Use the default LiteBus MessageMediator or override {nameof(StreamAsync)}.");

    /// <summary>
    ///     Evaluates the guard and validator stages for <paramref name="message" /> without running shortcuts,
    ///     pre-handlers, context loaders, or the main handler.
    /// </summary>
    /// <param name="message">The message instance to evaluate.</param>
    /// <param name="messageMediationSettings">Optional routing, context items, execution identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels evaluation before all decision stages complete.</param>
    /// <returns>The <see cref="MediationDecision" /> reached by the guard and validator stages.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="NotSupportedException">This mediator does not override the default evaluation implementation.</exception>
    /// <remarks>
    ///     Shortcuts, pre-handlers, context loaders, main handlers, post-handlers, completion handlers, and audit
    ///     capture do not run during evaluation, so idempotency keys and holds are never claimed.
    /// </remarks>
    Task<MediationDecision> EvaluateAsync(
        object message,
        MessageMediationSettings? messageMediationSettings = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException(
            $"{GetType().FullName} does not implement direct decision evaluation. Use the default LiteBus MessageMediator or override {nameof(EvaluateAsync)}.");
}
