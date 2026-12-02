using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Event handler that projects one event through a pure stateless projection inside its own transaction.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type projected by this handler.</typeparam>
/// <remarks>
///     The handler runs after the business write commits, so a projection failure never rolls back the command.
///     Redeliveries of the same event identifier are deduplicated by the transaction runner.
/// </remarks>
public sealed class StatelessProjectionHandler<TReadModel, TKey, TEvent> : IEventHandler<TEvent>
    where TReadModel : class
    where TKey : notnull
    where TEvent : notnull, IEvent
{
    /// <summary>
    ///     The pure stateless projection that computes read-model writes.
    /// </summary>
    private readonly IProjection<TReadModel, TKey, TEvent> projection;

    /// <summary>
    ///     The runner that applies writes transactionally with deduplication.
    /// </summary>
    private readonly IProjectionTransactionRunner runner;

    /// <summary>
    ///     The stable projection name used for deduplication.
    /// </summary>
    private readonly string projectionName;

    /// <summary>
    ///     The selector that extracts the unique event identifier from an event.
    /// </summary>
    private readonly Func<TEvent, string> eventIdSelector;

    /// <summary>
    ///     Initializes a new instance of the <see cref="StatelessProjectionHandler{TReadModel, TKey, TEvent}" /> class.
    /// </summary>
    /// <param name="projection">The pure stateless projection that computes read-model writes.</param>
    /// <param name="runner">The runner that applies writes transactionally with deduplication.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="eventIdSelector">The selector that extracts the unique event identifier from an event.</param>
    public StatelessProjectionHandler(
        IProjection<TReadModel, TKey, TEvent> projection,
        IProjectionTransactionRunner runner,
        string projectionName,
        Func<TEvent, string> eventIdSelector)
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(runner);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentNullException.ThrowIfNull(eventIdSelector);

        this.projection = projection;
        this.runner = runner;
        this.projectionName = projectionName;
        this.eventIdSelector = eventIdSelector;
    }

    /// <summary>
    ///     Gets the stable projection name used for deduplication.
    /// </summary>
    /// <value>The projection name stored in processed-event tracking.</value>
    public string ProjectionName => this.projectionName;

    /// <inheritdoc />
    public async Task HandleAsync(TEvent message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        var eventId = this.eventIdSelector(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);

        var writes = this.projection.Project(message);

        if (writes is null)
        {
            throw new InvalidOperationException(
                $"Projection '{this.projectionName}' returned a null write list for event '{message.GetType().FullName}'. Return an empty list when the event produces no writes.");
        }

        await this.runner.RunStatelessAsync<TReadModel, TKey, TEvent>(this.projectionName, eventId, writes, cancellationToken).ConfigureAwait(false);
    }
}
