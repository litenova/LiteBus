using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Testing.Projections;

/// <summary>
///     Assertion helpers that prove projection contracts against the in-memory runner.
/// </summary>
/// <remarks>
///     <para>
///         Every helper runs the projection under test through a real <see cref="InMemoryProjectionRunner" /> over a
///         fresh <see cref="InMemoryProjectionStore" />, so what is proven is the effective read-model state, not a
///         model of it. Stateless and stateful projections share the same helpers with semantics matched to each
///         contract: stateless idempotency means repeating the event leaves the same rows, while stateful
///         idempotency means redelivering the same event identifier is a deduplicated no-op.
///     </para>
///     <para>
///         Row comparison uses <see cref="EqualityComparer{T}.Default" /> unless a <c>valueComparer</c> is supplied,
///         so read models should implement value equality (records are the usual choice). Rows are ordered by their
///         key text before comparison, so insertion order never affects the verdict.
///     </para>
/// </remarks>
public static class ProjectionAssertions
{
    /// <summary>
    ///     Proves that projecting one event twice leaves the same read-model rows.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type projected by the projection.</typeparam>
    /// <param name="projection">The pure stateless projection under test.</param>
    /// <param name="message">The event to project twice.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="valueComparer">The optional read-model comparer; defaults to value equality.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the projection proves idempotent.</returns>
    /// <exception cref="ProjectionAssertionException">Repeating the event changed the read-model rows.</exception>
    public static async Task AssertIdempotent<TReadModel, TKey, TEvent>(
        IProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        string projectionName = "projection-under-test",
        IEqualityComparer<TReadModel>? valueComparer = null,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);
        var comparer = valueComparer ?? EqualityComparer<TReadModel>.Default;

        var first = projection.Project(message);
        ArgumentNullException.ThrowIfNull(first);

        await runner.RunStatelessAsync<TReadModel, TKey, TEvent>(projectionName, "first", first, cancellationToken).ConfigureAwait(false);
        var once = store.Snapshot<TReadModel, TKey>();

        var second = projection.Project(message);
        ArgumentNullException.ThrowIfNull(second);

        await runner.RunStatelessAsync<TReadModel, TKey, TEvent>(projectionName, "second", second, cancellationToken).ConfigureAwait(false);
        var twice = store.Snapshot<TReadModel, TKey>();

        AssertSnapshotsEqual(once, twice, comparer, $"Projecting event '{message.GetType().FullName}' twice changed the '{projectionName}' read model. Pure stateless projections must be effect-idempotent.");

        await runner.RunStatelessAsync<TReadModel, TKey, TEvent>(projectionName, "first", first, cancellationToken).ConfigureAwait(false);
        var redelivered = store.Snapshot<TReadModel, TKey>();

        AssertSnapshotsEqual(once, redelivered, comparer, $"Redelivering event '{message.GetType().FullName}' with the same identifier changed the '{projectionName}' read model. Deduplication keyed by event identifier and projection name must make redelivery a no-op.");
    }

    /// <summary>
    ///     Proves that redelivering one event identifier to a stateful projection is a deduplicated no-op.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type applied by the projection.</typeparam>
    /// <param name="projection">The pure stateful projection under test.</param>
    /// <param name="message">The event to redeliver.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="valueComparer">The optional read-model comparer; defaults to value equality.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when redelivery proves to be a no-op.</returns>
    /// <exception cref="ProjectionAssertionException">Redelivery changed the read-model rows.</exception>
    /// <remarks>
    ///     Accumulating projections intentionally change state on every new event, so this helper redelivers the
    ///     same event identifier twice. The second delivery must be deduplicated, which is what gives sum and
    ///     count projections their exactly-once effective semantics.
    /// </remarks>
    public static async Task AssertIdempotent<TReadModel, TKey, TEvent>(
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        string projectionName = "projection-under-test",
        IEqualityComparer<TReadModel>? valueComparer = null,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);
        var comparer = valueComparer ?? EqualityComparer<TReadModel>.Default;

        await runner.RunStatefulAsync<TReadModel, TKey, TEvent>(projectionName, "delivery", projection, message, cancellationToken).ConfigureAwait(false);
        var once = store.Snapshot<TReadModel, TKey>();

        await runner.RunStatefulAsync<TReadModel, TKey, TEvent>(projectionName, "delivery", projection, message, cancellationToken).ConfigureAwait(false);
        var redelivered = store.Snapshot<TReadModel, TKey>();

        AssertSnapshotsEqual(once, redelivered, comparer, $"Redelivering event '{message.GetType().FullName}' with the same identifier changed the '{projectionName}' read model. Deduplication keyed by event identifier and projection name must make redelivery a no-op.");
    }

    /// <summary>
    ///     Proves that an older event retried after a newer one never regresses a stateless read model.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type projected by the projection.</typeparam>
    /// <param name="projection">The pure stateless projection under test.</param>
    /// <param name="newer">The newer event, applied second in the out-of-order run.</param>
    /// <param name="older">The older event, retried after the newer one in the out-of-order run.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="valueComparer">The optional read-model comparer; defaults to value equality.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the out-of-order retry proves safe.</returns>
    /// <exception cref="ProjectionAssertionException">The out-of-order retry regressed the read-model rows.</exception>
    /// <remarks>
    ///     The helper compares older-then-newer against newer-then-older. Rows guarded by
    ///     <see cref="ProjectionWrite{TReadModel, TKey}.UpsertIfNewer" /> converge on both orders; rows written
    ///     with an unconditional write keep arrival order, and the helper fails in that case by design.
    /// </remarks>
    public static async Task AssertOutOfOrderSafe<TReadModel, TKey, TEvent>(
        IProjection<TReadModel, TKey, TEvent> projection,
        TEvent newer,
        TEvent older,
        string projectionName = "projection-under-test",
        IEqualityComparer<TReadModel>? valueComparer = null,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(newer);
        ArgumentNullException.ThrowIfNull(older);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        var comparer = valueComparer ?? EqualityComparer<TReadModel>.Default;

        var inOrder = await ApplySequenceAsync(projection, [older, newer], ordered: true, projectionName, cancellationToken).ConfigureAwait(false);
        var outOfOrder = await ApplySequenceAsync(projection, [older, newer], ordered: false, projectionName, cancellationToken).ConfigureAwait(false);

        AssertSnapshotsEqual(inOrder, outOfOrder, comparer, $"Retrying the older event after the newer one regressed the '{projectionName}' read model. Guard versioned rows with UpsertIfNewer so out-of-order retries never regress newer state.");
    }

    /// <summary>
    ///     Proves that an older event retried after a newer one never regresses a stateful read model.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type applied by the projection.</typeparam>
    /// <param name="projection">The pure stateful projection under test.</param>
    /// <param name="newer">The newer event, applied first.</param>
    /// <param name="older">The older event, retried after the newer one.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="valueComparer">The optional read-model comparer; defaults to value equality.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when the out-of-order retry proves safe.</returns>
    /// <exception cref="ProjectionAssertionException">The out-of-order retry regressed the read-model rows.</exception>
    /// <remarks>
    ///     The helper compares newer-alone against newer-then-older. Read models that implement
    ///     <see cref="IVersionedReadModel" /> with a monotonic <c>SourceVersion</c> skip the stale retry; a
    ///     projection that is order-safe by construction (for example a maximum) passes without versions.
    /// </remarks>
    public static async Task AssertOutOfOrderSafe<TReadModel, TKey, TEvent>(
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent newer,
        TEvent older,
        string projectionName = "projection-under-test",
        IEqualityComparer<TReadModel>? valueComparer = null,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(newer);
        ArgumentNullException.ThrowIfNull(older);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        var comparer = valueComparer ?? EqualityComparer<TReadModel>.Default;

        var newerOnly = await ApplyStatefulSequenceAsync(projection, [newer], projectionName, cancellationToken).ConfigureAwait(false);
        var retried = await ApplyStatefulSequenceAsync(projection, [newer, older], projectionName, cancellationToken).ConfigureAwait(false);

        AssertSnapshotsEqual(newerOnly, retried, comparer, $"Retrying the older event after the newer one regressed the '{projectionName}' read model. Implement IVersionedReadModel with a monotonic SourceVersion so stale stateful retries are skipped.");
    }

    /// <summary>
    ///     Proves that live application and a full rebuild of one event stream converge on the same rows.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type projected by the projection.</typeparam>
    /// <param name="projection">The pure stateless projection under test.</param>
    /// <param name="events">The event stream applied to both stores.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="valueComparer">The optional read-model comparer; defaults to value equality.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when live and rebuilt rows match.</returns>
    /// <exception cref="ProjectionAssertionException">Live and rebuilt rows differ.</exception>
    /// <remarks>
    ///     Both runs share the same projection instance, so a projection that depends on hidden ambient state
    ///     (clocks, random values, or mutable captured state) diverges and the helper fails by design.
    /// </remarks>
    public static async Task AssertLiveMatchesRebuilt<TReadModel, TKey, TEvent>(
        IProjection<TReadModel, TKey, TEvent> projection,
        IReadOnlyList<TEvent> events,
        string projectionName = "projection-under-test",
        IEqualityComparer<TReadModel>? valueComparer = null,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        var comparer = valueComparer ?? EqualityComparer<TReadModel>.Default;

        var live = await ApplySequenceAsync(projection, events, ordered: true, projectionName, cancellationToken).ConfigureAwait(false);
        var rebuilt = await ApplySequenceAsync(projection, events, ordered: true, projectionName, cancellationToken).ConfigureAwait(false);

        AssertSnapshotsEqual(live, rebuilt, comparer, $"The live '{projectionName}' read model differs from its rebuild over the same event stream. Projections must be pure functions of their events with no hidden ambient state.");
    }

    /// <summary>
    ///     Proves that live application and a full rebuild of one event stream converge on the same rows.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type applied by the projection.</typeparam>
    /// <param name="projection">The pure stateful projection under test.</param>
    /// <param name="events">The event stream applied to both stores.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="valueComparer">The optional read-model comparer; defaults to value equality.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task that completes when live and rebuilt rows match.</returns>
    /// <exception cref="ProjectionAssertionException">Live and rebuilt rows differ.</exception>
    /// <remarks>
    ///     Both runs share the same projection instance, so a projection that depends on hidden ambient state
    ///     (clocks, random values, or mutable captured state) diverges and the helper fails by design.
    /// </remarks>
    public static async Task AssertLiveMatchesRebuilt<TReadModel, TKey, TEvent>(
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        IReadOnlyList<TEvent> events,
        string projectionName = "projection-under-test",
        IEqualityComparer<TReadModel>? valueComparer = null,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(events);
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);

        var comparer = valueComparer ?? EqualityComparer<TReadModel>.Default;

        var live = await ApplyStatefulSequenceAsync(projection, events, projectionName, cancellationToken).ConfigureAwait(false);
        var rebuilt = await ApplyStatefulSequenceAsync(projection, events, projectionName, cancellationToken).ConfigureAwait(false);

        AssertSnapshotsEqual(live, rebuilt, comparer, $"The live '{projectionName}' read model differs from its rebuild over the same event stream. Projections must be pure functions of their events with no hidden ambient state.");
    }

    /// <summary>
    ///     Applies one stateless event sequence to a fresh store and captures its rows.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type projected by the projection.</typeparam>
    /// <param name="projection">The pure stateless projection under test.</param>
    /// <param name="events">The event stream to apply.</param>
    /// <param name="ordered">The value indicating whether events apply in stream order.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stored rows after the sequence completes.</returns>
    private static async Task<IReadOnlyList<KeyValuePair<TKey, TReadModel>>> ApplySequenceAsync<TReadModel, TKey, TEvent>(
        IProjection<TReadModel, TKey, TEvent> projection,
        IReadOnlyList<TEvent> events,
        bool ordered,
        string projectionName,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);
        var sequence = ordered ? events : events.Reverse().ToArray();

        for (var index = 0; index < sequence.Count; index++)
        {
            var writes = projection.Project(sequence[index]);
            ArgumentNullException.ThrowIfNull(writes);

            await runner.RunStatelessAsync<TReadModel, TKey, TEvent>(projectionName, $"event-{index}", writes, cancellationToken).ConfigureAwait(false);
        }

        return store.Snapshot<TReadModel, TKey>();
    }

    /// <summary>
    ///     Applies one stateful event sequence to a fresh store and captures its rows.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The event type applied by the projection.</typeparam>
    /// <param name="projection">The pure stateful projection under test.</param>
    /// <param name="events">The event stream to apply.</param>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stored rows after the sequence completes.</returns>
    private static async Task<IReadOnlyList<KeyValuePair<TKey, TReadModel>>> ApplyStatefulSequenceAsync<TReadModel, TKey, TEvent>(
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        IReadOnlyList<TEvent> events,
        string projectionName,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
        where TEvent : IEvent
    {
        var store = new InMemoryProjectionStore();
        var runner = new InMemoryProjectionRunner(store);

        for (var index = 0; index < events.Count; index++)
        {
            await runner.RunStatefulAsync<TReadModel, TKey, TEvent>(projectionName, $"event-{index}", projection, events[index], cancellationToken).ConfigureAwait(false);
        }

        return store.Snapshot<TReadModel, TKey>();
    }

    /// <summary>
    ///     Compares two read-model snapshots ordered by key text.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="expected">The expected stored rows.</param>
    /// <param name="actual">The actual stored rows.</param>
    /// <param name="valueComparer">The read-model comparer.</param>
    /// <param name="failureMessage">The message reported when the snapshots differ.</param>
    /// <exception cref="ProjectionAssertionException">The snapshots differ.</exception>
    private static void AssertSnapshotsEqual<TReadModel, TKey>(
        IReadOnlyList<KeyValuePair<TKey, TReadModel>> expected,
        IReadOnlyList<KeyValuePair<TKey, TReadModel>> actual,
        IEqualityComparer<TReadModel> valueComparer,
        string failureMessage)
        where TReadModel : class
        where TKey : notnull
    {
        var orderedExpected = expected.OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal).ToArray();
        var orderedActual = actual.OrderBy(pair => pair.Key.ToString(), StringComparer.Ordinal).ToArray();

        if (orderedExpected.Length != orderedActual.Length)
        {
            throw new ProjectionAssertionException(
                $"{failureMessage} Expected {orderedExpected.Length} row(s) but observed {orderedActual.Length}.");
        }

        for (var index = 0; index < orderedExpected.Length; index++)
        {
            if (!EqualityComparer<TKey>.Default.Equals(orderedExpected[index].Key, orderedActual[index].Key) ||
                !valueComparer.Equals(orderedExpected[index].Value, orderedActual[index].Value))
            {
                throw new ProjectionAssertionException(
                    $"{failureMessage} Row '{orderedExpected[index].Key}' differs: expected '{orderedExpected[index].Value}' but observed '{orderedActual[index].Value}'.");
            }
        }
    }
}
