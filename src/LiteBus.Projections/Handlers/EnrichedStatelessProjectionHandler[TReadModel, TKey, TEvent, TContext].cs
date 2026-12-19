using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Event handler that projects one event and its loaded context through a pure enriched stateless projection inside its own transaction.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type projected by this handler.</typeparam>
/// <typeparam name="TContext">The loaded context type supplied to the projection.</typeparam>
/// <remarks>
///     <para>
///         Taking <see cref="IMessageContext{TContext}" /> through the constructor lets the startup composition check
///         require an unambiguous <see cref="IMessageContextLoader{TMessage, TContext}" /> for <typeparamref name="TEvent" />,
///         while keeping the handler execution transactional and deduplicated by event identifier.
///     </para>
/// </remarks>
public sealed class EnrichedStatelessProjectionHandler<TReadModel, TKey, TEvent, TContext> : IEventHandler<TEvent>
    where TReadModel : class
    where TKey : notnull
    where TEvent : notnull
{
    /// <summary>
    ///     The pure enriched stateless projection that computes read-model writes.
    /// </summary>
    private readonly IEnrichedProjection<TReadModel, TKey, TEvent, TContext> _projection;

    /// <summary>
    ///     The scoped carrier exposing the loaded context produced for this mediation.
    /// </summary>
    private readonly IMessageContext<TContext> _messageContext;

    /// <summary>
    ///     The runner that applies writes transactionally with deduplication.
    /// </summary>
    private readonly IProjectionTransactionRunner _runner;

    /// <summary>
    ///     The execution context of the mediation being handled, carrying the durable event identifier.
    /// </summary>
    private readonly IExecutionContext _executionContext;

    /// <summary>
    ///     The registration that names this handler and carries its event identifier selector.
    /// </summary>
    private readonly ProjectionDescriptor _descriptor;

    /// <summary>
    ///     Initializes a new instance of the <see cref="EnrichedStatelessProjectionHandler{TReadModel, TKey, TEvent, TContext}" /> class.
    /// </summary>
    /// <param name="projection">The pure enriched stateless projection that computes read-model writes.</param>
    /// <param name="messageContext">The scoped carrier exposing the loaded context produced for this mediation.</param>
    /// <param name="runner">The runner that applies writes transactionally with deduplication.</param>
    /// <param name="executionContext">The execution context of the mediation being handled.</param>
    /// <param name="projections">The projection registry holding this handler's registration.</param>
    /// <exception cref="InvalidOperationException">
    ///     No projection registration uses the runtime type of <paramref name="projection" />, or several do, so the
    ///     handler cannot name itself.
    /// </exception>
    public EnrichedStatelessProjectionHandler(
        IEnrichedProjection<TReadModel, TKey, TEvent, TContext> projection,
        IMessageContext<TContext> messageContext,
        IProjectionTransactionRunner runner,
        IExecutionContext executionContext,
        IProjectionRegistry projections)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(messageContext);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(executionContext);
        ArgumentNullException.ThrowIfNull(projections);

        _projection = projection;
        _messageContext = messageContext;
        _runner = runner;
        _executionContext = executionContext;
        _descriptor = ProjectionHandlerHelpers.FindDescriptor(projection, projections, nameof(ProjectionModuleBuilder.RegisterEnrichedStateless));
    }

    /// <summary>
    ///     Gets the stable projection name used for deduplication.
    /// </summary>
    /// <value>The projection name stored in processed-event tracking.</value>
    public string ProjectionName => _descriptor.ProjectionName;

    /// <inheritdoc />
    public async Task HandleAsync(TEvent message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var eventId = ProjectionHandlerHelpers.ResolveEventId(_descriptor, _executionContext, message);
        var context = _messageContext.Value;
        var writes = _projection.Project(message, context);

        if (writes is null)
        {
            throw new InvalidOperationException(
                $"Projection '{_descriptor.ProjectionName}' returned a null write list for event '{message.GetType().FullName}'. Return an empty list when the event produces no writes.");
        }

        await _runner.RunStatelessAsync<TReadModel, TKey, TEvent>(_descriptor.ProjectionName, eventId, writes, cancellationToken).ConfigureAwait(false);
    }
}
