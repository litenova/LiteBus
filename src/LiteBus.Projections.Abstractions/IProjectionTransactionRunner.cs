using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Projections.Abstractions;

/// <summary>
///     Runs stateless and stateful projections in their own atomic transaction, deduplicated
///     per event identifier and projection name.
/// </summary>
/// <remarks>
///     A redelivery of an event identifier already processed under the same projection name
///     returns without applying writes again. Implementations claim the deduplication marker
///     in the same transaction as the read-model writes.
/// </remarks>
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
    /// <param name="cancellationToken">Cancels the run before the transaction commits.</param>
    /// <returns>A task that completes when the writes commit, or when the event was already processed.</returns>
    /// <exception cref="System.ArgumentException"><paramref name="projectionName" /> or <paramref name="eventId" /> is blank.</exception>
    /// <exception cref="System.ArgumentNullException"><paramref name="writes" /> is <see langword="null" />.</exception>
    /// <exception cref="System.OperationCanceledException">The run was cancelled before commit.</exception>
    Task RunStatelessAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull;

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
    /// <param name="cancellationToken">Cancels the run before the transaction commits.</param>
    /// <returns>A task that completes when the projection commits, or when the event was already processed.</returns>
    /// <exception cref="System.ArgumentException"><paramref name="projectionName" /> or <paramref name="eventId" /> is blank.</exception>
    /// <exception cref="System.ArgumentNullException"><paramref name="projection" /> or <paramref name="message" /> is <see langword="null" />.</exception>
    /// <exception cref="System.OperationCanceledException">The run was cancelled before commit.</exception>
    /// <remarks>
    ///     On a concurrency conflict the runner reloads the current rows and re-runs the pure
    ///     projection, up to the configured retry limit, then throws
    ///     <c>ProjectionConcurrencyException</c> after the retries are exhausted.
    /// </remarks>
    Task RunStatefulAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull;
}
