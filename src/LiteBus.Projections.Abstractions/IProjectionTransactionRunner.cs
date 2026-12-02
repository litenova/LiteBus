using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Executes stateless and stateful projections inside their own atomic transaction with per-event deduplication.
/// </summary>
public interface IProjectionTransactionRunner
{
    /// <summary>
    ///     Applies stateless projection writes transactionally with deduplication keyed by <paramref name="eventId" /> and <paramref name="projectionName" />.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model type.</typeparam>
    /// <typeparam name="TKey">The read-model key type.</typeparam>
    /// <typeparam name="TEvent">The source event type.</typeparam>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="writes">The ordered writes produced by the stateless projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous transactional write.</returns>
    Task RunStatelessAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent;

    /// <summary>
    ///     Executes a stateful projection transactionally with deduplication and optimistic concurrency retry.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model type.</typeparam>
    /// <typeparam name="TKey">The read-model key type.</typeparam>
    /// <typeparam name="TEvent">The source event type.</typeparam>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="projection">The pure stateful projection instance.</param>
    /// <param name="message">The event to apply.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous transactional execution.</returns>
    Task RunStatefulAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent;
}
