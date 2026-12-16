using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     In-memory <see cref="IProjectionTransactionRunner" /> that applies projections after the command commits.
/// </summary>
/// <remarks>
///     <para>
///         The runner executes each projection in its own unit of work, separate from the business write, so a
///         projection failure never rolls back the committed command. Deduplication keyed by
///         <c>(EventId, ProjectionName)</c> and the read-model writes commit under <see cref="InMemoryProjectionStore" />,
///         which is the in-memory equivalent of claiming the deduplication row inside the read-model transaction.
///     </para>
///     <para>
///         Stateful projections retry on <see cref="ProjectionConcurrencyException" /> by reloading current state
///         and re-running the pure <c>Apply</c> function, up to
///         <see cref="ProjectionOptions.MaxConcurrencyRetries" /> retries. Monotonic version guards keep
///         out-of-order retries from regressing newer state: <see cref="ProjectionWrite{TReadModel, TKey}.UpsertIfNewer" />
///         stamps its explicit version, and every other successful write of a value that implements
///         <see cref="IVersionedReadModel" /> stamps the value version.
///     </para>
/// </remarks>
public sealed class InMemoryProjectionRunner : IProjectionTransactionRunner
{
    /// <summary>
    ///     The in-memory read-model storage that backs projection transactions.
    /// </summary>
    private readonly InMemoryProjectionStore _store;

    /// <summary>
    ///     The execution behavior such as optimistic concurrency retry limits.
    /// </summary>
    private readonly ProjectionOptions _options;

    /// <summary>
    ///     Initializes a new instance of the <see cref="InMemoryProjectionRunner" /> class.
    /// </summary>
    /// <param name="store">The in-memory read-model storage that backs projection transactions.</param>
    public InMemoryProjectionRunner(InMemoryProjectionStore store)
        : this(store, new ProjectionOptions())
    {
    }

    /// <summary>
    ///     Initializes a new instance of the <see cref="InMemoryProjectionRunner" /> class.
    /// </summary>
    /// <param name="store">The in-memory read-model storage that backs projection transactions.</param>
    /// <param name="options">The execution behavior, or <see langword="null" /> for defaults.</param>
    public InMemoryProjectionRunner(InMemoryProjectionStore store, ProjectionOptions? options)
    {
        ArgumentNullException.ThrowIfNull(store);

        options ??= new ProjectionOptions();
        options.Validate();

        _store = store;
        _options = options;
    }

    /// <inheritdoc />
    public Task RunStatelessAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentNullException.ThrowIfNull(writes);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_store.SyncRoot)
        {
            if (_store.IsProcessed(projectionName, eventId))
            {
                return Task.CompletedTask;
            }

            // The event is marked processed only after every write succeeds, and a failed attempt restores the
            // snapshot taken here so no partial write or marker survives it.
            var snapshot = _store.CaptureSnapshot();

            try
            {
                foreach (var write in writes)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ArgumentNullException.ThrowIfNull(write);

                    switch (write)
                    {
                        case ProjectionWrite<TReadModel, TKey>.Upsert upsert:
                            ArgumentNullException.ThrowIfNull(upsert.Value);
                            _store.Upsert(upsert.Key, upsert.Value);
                            break;
                        case ProjectionWrite<TReadModel, TKey>.InsertIfAbsent insertAbsent:
                            ArgumentNullException.ThrowIfNull(insertAbsent.Value);
                            _store.TryInsertIfAbsent(insertAbsent.Key, insertAbsent.Value);
                            break;
                        case ProjectionWrite<TReadModel, TKey>.UpsertIfNewer upsertIfNewer:
                            ArgumentNullException.ThrowIfNull(upsertIfNewer.Value);
                            _store.TryUpsertIfNewer(upsertIfNewer.Key, upsertIfNewer.Value, upsertIfNewer.SourceVersion);
                            break;
                        case ProjectionWrite<TReadModel, TKey>.Delete delete:
                            _store.Remove<TReadModel, TKey>(delete.Key);
                            break;
                        case ProjectionWrite<TReadModel, TKey>.DeleteWhere deleteWhere:
                            ArgumentNullException.ThrowIfNull(deleteWhere.Predicate);
                            var compiled = deleteWhere.Predicate.Compile();
                            _store.RemoveWhere<TReadModel, TKey>(compiled);
                            break;
                        default:
                            throw new InvalidOperationException(
                                $"Projection '{projectionName}' emitted an unknown write of type '{write.GetType().FullName}'.");
                    }
                }

                _store.TryMarkProcessed(projectionName, eventId);
            }
            catch
            {
                _store.RestoreSnapshot(snapshot);
                throw;
            }
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task RunStatefulAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        CancellationToken cancellationToken = default)
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);
        ArgumentNullException.ThrowIfNull(projection);
        ArgumentNullException.ThrowIfNull(message);
        cancellationToken.ThrowIfCancellationRequested();

        var attempts = Math.Max(1, _options.MaxConcurrencyRetries + 1);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                ApplyStateful(projectionName, eventId, projection, message, cancellationToken);
                return Task.CompletedTask;
            }
            catch (ProjectionConcurrencyException) when (attempt < attempts - 1)
            {
            }
        }
    }

    /// <summary>
    ///     Applies one stateful projection attempt: claims the event, reloads current rows, and persists updates.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <typeparam name="TEvent">The source event type.</typeparam>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="projection">The pure stateful projection instance.</param>
    /// <param name="message">The event to apply.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <exception cref="ProjectionConcurrencyException">A concurrent writer changed a row under this attempt.</exception>
    private void ApplyStateful<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        lock (_store.SyncRoot)
        {
            if (_store.IsProcessed(projectionName, eventId))
            {
                return;
            }

            // A failed attempt restores the snapshot taken here, so no partial row, version, or marker
            // survives it and the retry reloads the state the attempt started from.
            var snapshot = _store.CaptureSnapshot();

            try
            {
                var keys = projection.KeysFor(message);

                if (keys is null)
                {
                    throw new InvalidOperationException(
                        $"Projection '{projectionName}' returned a null key list for event '{message.GetType().FullName}'. Return an empty list when no rows are affected.");
                }

                foreach (var key in keys)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    ArgumentNullException.ThrowIfNull(key);

                    var current = _store.Load<TReadModel, TKey>(key);
                    var next = projection.Apply(key, current, message);

                    if (next is null)
                    {
                        if (current is not null)
                        {
                            _store.Remove<TReadModel, TKey>(key);
                        }

                        continue;
                    }

                    if (next is IVersionedReadModel nextVersioned &&
                        current is IVersionedReadModel currentVersioned &&
                        nextVersioned.SourceVersion < currentVersioned.SourceVersion)
                    {
                        continue;
                    }

                    if (next is IVersionedReadModel stamped)
                    {
                        _store.UpsertVersioned(key, next, stamped.SourceVersion);
                    }
                    else
                    {
                        _store.Upsert(key, next);
                    }
                }

                _store.TryMarkProcessed(projectionName, eventId);
            }
            catch
            {
                _store.RestoreSnapshot(snapshot);
                throw;
            }
        }
    }
}
