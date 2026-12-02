using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Event handler that projects one event through a pure stateless projection inside its own transaction.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type projected by this handler.</typeparam>
/// <remarks>
///     <para>
///         The handler runs after the business write commits, so a projection failure never rolls back the command.
///         Redeliveries of the same event identifier are deduplicated by the transaction runner.
///     </para>
///     <para>
///         The handler resolves everything it needs from the container: the projection, the transaction runner, the
///         ambient execution context, and the projection registry that names it. The registration and the handler
///         are plain type registrations, the same shape every axis module writes, so a module that builds later
///         repeats an identical binding instead of conflicting with it. The projection name and the optional event
///         identifier selector come from the handler's own <see cref="ProjectionDescriptor" />, found by the
///         projection runtime type, which is unique per composition because the dependency registry rejects a second
///         projection over the same contract.
///     </para>
/// </remarks>
public sealed class StatelessProjectionHandler<TReadModel, TKey, TEvent> : IEventHandler<TEvent>
    where TReadModel : class
    where TKey : notnull
    where TEvent : notnull, IEvent
{
    /// <summary>
    ///     The pure stateless projection that computes read-model writes.
    /// </summary>
    private readonly IProjection<TReadModel, TKey, TEvent> _projection;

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
    ///     Initializes a new instance of the <see cref="StatelessProjectionHandler{TReadModel, TKey, TEvent}" /> class.
    /// </summary>
    /// <param name="projection">The pure stateless projection that computes read-model writes.</param>
    /// <param name="runner">The runner that applies writes transactionally with deduplication.</param>
    /// <param name="executionContext">The execution context of the mediation being handled.</param>
    /// <param name="projections">The projection registry holding this handler's registration.</param>
    /// <exception cref="InvalidOperationException">
    ///     No projection registration uses the runtime type of <paramref name="projection" />, or several do, so the
    ///     handler cannot name itself.
    /// </exception>
    public StatelessProjectionHandler(
        IProjection<TReadModel, TKey, TEvent> projection,
        IProjectionTransactionRunner runner,
        IExecutionContext executionContext,
        IProjectionRegistry projections)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentNullException.ThrowIfNull(executionContext);
        ArgumentNullException.ThrowIfNull(projections);

        _projection = projection;
        _runner = runner;
        _executionContext = executionContext;
        _descriptor = FindDescriptor(projection, projections);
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

        var selector = _descriptor.EventIdSelector;
        var eventId = selector is null
            ? ProjectionEventIdResolver.ResolveFromContext(_executionContext)
            : selector(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);

        var writes = _projection.Project(message);

        if (writes is null)
        {
            throw new InvalidOperationException(
                $"Projection '{_descriptor.ProjectionName}' returned a null write list for event '{message.GetType().FullName}'. Return an empty list when the event produces no writes.");
        }

        await _runner.RunStatelessAsync<TReadModel, TKey, TEvent>(_descriptor.ProjectionName, eventId, writes, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Finds the single registration for one projection runtime type.
    /// </summary>
    /// <param name="projection">The projection instance the handler was built around.</param>
    /// <param name="projections">The projection registry holding every registration.</param>
    /// <returns>The registration for <paramref name="projection" />.</returns>
    /// <exception cref="InvalidOperationException">
    ///     No registration uses the runtime type of <paramref name="projection" />, or several do.
    /// </exception>
    private static ProjectionDescriptor FindDescriptor(
        IProjection<TReadModel, TKey, TEvent> projection,
        IProjectionRegistry projections)
    {
        var projectionType = projection.GetType();

        return projections.List().Where(descriptor => descriptor.ProjectionType == projectionType).ToList() switch
        {
            [var single] => single,
            [] => throw new InvalidOperationException(
                $"No projection is registered for projection type '{projectionType.FullName}'. Register it with ProjectionModuleBuilder.RegisterStateless before resolving its handler."),
            var many => throw new InvalidOperationException(
                $"Projection type '{projectionType.FullName}' is registered under several names " +
                $"({string.Join(", ", many.Select(descriptor => $"'{descriptor.ProjectionName}'"))}), " +
                "so its handler cannot choose one. Register the projection once."),
        };
    }
}
