using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Event handler that applies one event through a pure stateful projection inside its own transaction.
/// </summary>
/// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
/// <typeparam name="TKey">The primary key type of the read model.</typeparam>
/// <typeparam name="TEvent">The event type applied by this handler.</typeparam>
/// <remarks>
///     The handler runs after the business write commits, so a projection failure never rolls back the command.
///     Redeliveries of the same event identifier are deduplicated by the transaction runner, which gives
///     exactly-once effective semantics to accumulating projections.
/// </remarks>
public sealed class StatefulProjectionHandler<TReadModel, TKey, TEvent> : IEventHandler<TEvent>
    where TReadModel : class
    where TKey : notnull
    where TEvent : notnull, IEvent
{
    /// <summary>
    ///     The pure stateful projection that computes updated read-model rows.
    /// </summary>
    private readonly IStatefulProjection<TReadModel, TKey, TEvent> projection;

    /// <summary>
    ///     The runner that applies the projection transactionally with deduplication.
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
    ///     Initializes a new instance of the <see cref="StatefulProjectionHandler{TReadModel, TKey, TEvent}" /> class.
    /// </summary>
    /// <param name="projection">The pure stateful projection that computes updated read-model rows.</param>
    /// <param name="runner">The runner that applies the projection transactionally with deduplication.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="eventIdSelector">The selector that extracts the unique event identifier from an event.</param>
    public StatefulProjectionHandler(
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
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

        await this.runner.RunStatefulAsync<TReadModel, TKey, TEvent>(this.projectionName, eventId, this.projection, message, cancellationToken).ConfigureAwait(false);
    }
}
