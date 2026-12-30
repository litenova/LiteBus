using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Event handler that applies one event and its loaded context through a pure enriched stateful projection inside its own transaction.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type applied by this handler.</typeparam>
/// <typeparam name="TContext">The loaded context type supplied to the projection.</typeparam>
/// <remarks>
///     Injecting <see cref="IMessageContext{TContext}" /> through the constructor lets the startup
///     composition check require an unambiguous
///     <see cref="IMessageContextLoader{TMessage, TContext}" /> for <typeparamref name="TEvent" />.
///     The loaded context is bound into the projection for the whole transaction, including retries.
/// </remarks>
public sealed class EnrichedStatefulProjectionHandler<TReadModel, TKey, TEvent, TContext> : IEventHandler<TEvent>
    where TReadModel : class
    where TKey : notnull
    where TEvent : notnull
{
    private readonly IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext> _projection;

    private readonly IMessageContext<TContext> _messageContext;

    private readonly IProjectionTransactionRunner _runner;

    private readonly IExecutionContext _executionContext;

    private readonly ProjectionDescriptor _descriptor;

    /// <summary>
    ///     Creates the handler from the projection, its loaded context, the transaction runner,
    ///     and the projection registry.
    /// </summary>
    /// <param name="projection">The pure enriched stateful projection that computes updated read-model rows.</param>
    /// <param name="messageContext">The scoped carrier exposing the loaded context produced for this mediation.</param>
    /// <param name="runner">The runner that applies the projection transactionally with deduplication.</param>
    /// <param name="executionContext">The execution context of the mediation being handled.</param>
    /// <param name="projections">The projection registry holding this handler's registration.</param>
    /// <exception cref="ArgumentNullException">Any argument is <see langword="null" />.</exception>
    /// <exception cref="InvalidOperationException">
    ///     No projection registration uses the runtime type of <paramref name="projection" />, or several do, so the
    ///     handler cannot name itself.
    /// </exception>
    public EnrichedStatefulProjectionHandler(
        IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext> projection,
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
        _descriptor = ProjectionHandlerHelpers.FindDescriptor(projection, projections, nameof(ProjectionModuleBuilder.RegisterEnrichedStateful));
    }

    /// <summary>
    ///     Stable projection name used for deduplication.
    /// </summary>
    /// <value>The projection name from the registration, stored in processed-event tracking.</value>
    public string ProjectionName => _descriptor.ProjectionName;

    /// <inheritdoc />
    public async Task HandleAsync(TEvent message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var eventId = ProjectionHandlerHelpers.ResolveEventId(_descriptor, _executionContext, message);
        var context = _messageContext.Value;
        var adapter = new EnrichedStatefulProjectionAdapter(_projection, context);

        await _runner.RunStatefulAsync<TReadModel, TKey, TEvent>(_descriptor.ProjectionName, eventId, adapter, message, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Adapts an <see cref="IEnrichedStatefulProjection{TReadModel, TKey, TEvent, TContext}" /> with its loaded context
    ///     to the <see cref="IStatefulProjection{TReadModel, TKey, TEvent}" /> contract expected by transaction runners.
    /// </summary>
    private sealed class EnrichedStatefulProjectionAdapter : IStatefulProjection<TReadModel, TKey, TEvent>
    {
        private readonly IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext> _projection;

        private readonly TContext _context;

        /// <summary>
        ///     Creates an adapter that binds one loaded context to the enriched projection.
        /// </summary>
        /// <param name="projection">The underlying enriched stateful projection.</param>
        /// <param name="context">The loaded context captured for this mediation.</param>
        public EnrichedStatefulProjectionAdapter(
            IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext> projection,
            TContext context)
        {
            _projection = projection;
            _context = context;
        }

        /// <inheritdoc />
        public IReadOnlyList<TKey> KeysFor(TEvent message)
        {
            return _projection.KeysFor(message, _context);
        }

        /// <inheritdoc />
        public TReadModel? Apply(TKey key, TReadModel? current, TEvent message)
        {
            return _projection.Apply(key, current, message, _context);
        }
    }
}
