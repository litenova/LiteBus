using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.Linq;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using JasperFx;
using LiteBus.Messaging.Abstractions;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using Marten;
using Marten.Exceptions;

namespace LiteBus.Projections.Storage.Marten;

/// <summary>
///     Marten-backed projection transaction runner with per-attempt transactions and same-transaction deduplication.
/// </summary>
/// <remarks>
///     <para>
///         Every attempt opens its own short lightweight session from <see cref="IDocumentStore" /> and commits
///         it before returning, so one singleton instance serves every mediation and a projection failure never
///         rolls back the business write that already committed. The deduplication marker and the read-model
///         writes commit in one <c>SaveChangesAsync</c>, so claiming <c>(EventId, ProjectionName)</c> and
///         applying the writes is atomic exactly as the specification requires.
///     </para>
///     <para>
///         A redelivered event finds its marker on load and returns before anything is stored. Two concurrent
///         deliveries of one event contend on the marker insert, and the loser reloads the marker after its
///         conflict and returns as a duplicate instead of failing.
///     </para>
///     <para>
///         Read-model rows are stored as <see cref="MartenProjectionDocument" /> wrappers, which carry
///         <c>UseOptimisticConcurrency</c>, so a concurrent writer that commits first makes the loser fail its
///         commit. Each of those Marten failures is mapped to <see cref="ProjectionConcurrencyException" />.
///         Both projection kinds retry by reloading current rows and re-running the attempt, up to
///         <see cref="ProjectionOptions.MaxConcurrencyRetries" /> retries; stateful projections re-run the pure
///         <c>Apply</c> function against the reloaded rows.
///     </para>
///     <para>
///         Monotonic version guards compare the incoming version against the stored
///         <see cref="MartenProjectionDocument.SourceVersion" />, so an out-of-order retry never regresses newer
///         state. Stateful versioned results additionally skip when the incoming version is older than the
///         currently stored read model, which mirrors the in-memory runner exactly.
///     </para>
///     <para>
///         Delete predicates run against the read model, not the wrapper document, so matching rows are loaded
///         and filtered in memory before their identities are deleted. The enumeration uses a synchronous query
///         because the predicate can only be compiled client-side after deserialization; deletion stays an
///         administrative path and never the hot projection loop.
///     </para>
///     <para>
///         The storage conflict catch stays broad with a filter, like the saga store, because a batched commit
///         can report several failures in one <see cref="AggregateException" />, and its
///         <see cref="Exception.InnerException" /> is only the first of them, so matching on one exception type
///         alone can miss the storage error that matters. Only conflicts the filter recognizes are mapped; every
///         other failure propagates to the caller.
///     </para>
/// </remarks>
public sealed class MartenProjectionTransactionRunner : IProjectionTransactionRunner
{
    /// <summary>
    ///     The time provider used to stamp processed markers and row timestamps.
    /// </summary>
    private readonly TimeProvider clock;

    /// <summary>
    ///     The execution behavior such as optimistic concurrency retry limits.
    /// </summary>
    private readonly ProjectionOptions execution;

    /// <summary>
    ///     The serializer used to convert read-model values to JSON payloads.
    /// </summary>
    private readonly IMessageSerializer serializer;

    /// <summary>
    ///     The Marten document store each attempt opens its short session from.
    /// </summary>
    private readonly IDocumentStore store;

    /// <summary>
    ///     Initializes a new instance of the <see cref="MartenProjectionTransactionRunner" /> class.
    /// </summary>
    /// <param name="store">The application-owned Marten document store.</param>
    /// <param name="serializer">The serializer used to convert read-model values to JSON payloads.</param>
    /// <param name="storeOptions">The projection store options.</param>
    /// <param name="options">The execution behavior, or <see langword="null" /> for defaults.</param>
    /// <param name="clock">The time provider used to stamp processed markers and row timestamps.</param>
    public MartenProjectionTransactionRunner(
        IDocumentStore store,
        IMessageSerializer serializer,
        MartenProjectionStoreOptions? storeOptions = null,
        ProjectionOptions? options = null,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(serializer);

        // The options carry no settings yet; the parameter exists so later settings plug in without
        // changing the registration shape.
        _ = storeOptions;

        options ??= new ProjectionOptions();
        options.Validate();

        this.store = store;
        this.serializer = serializer;
        this.execution = options;
        this.clock = clock ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task RunStatelessAsync<TReadModel, TKey, TEvent>(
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

        var attempts = Math.Max(1, this.execution.MaxConcurrencyRetries + 1);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await this.ApplyStatelessAsync<TReadModel, TKey, TEvent>(projectionName, eventId, writes, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (ProjectionConcurrencyException) when (attempt < attempts - 1)
            {
            }
        }
    }

    /// <inheritdoc />
    public async Task RunStatefulAsync<TReadModel, TKey, TEvent>(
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

        var attempts = Math.Max(1, this.execution.MaxConcurrencyRetries + 1);

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                await this.ApplyStatefulAsync(projectionName, eventId, projection, message, cancellationToken).ConfigureAwait(false);
                return;
            }
            catch (ProjectionConcurrencyException) when (attempt < attempts - 1)
            {
            }
        }
    }

    /// <summary>
    ///     Applies one stateless projection attempt: claims the event, stages the ordered writes, and commits them
    ///     with the deduplication marker in one transaction.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The read-model key type.</typeparam>
    /// <typeparam name="TEvent">The source event type.</typeparam>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="writes">The ordered writes produced by the stateless projection.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous transactional write.</returns>
    private async Task ApplyStatelessAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IReadOnlyList<ProjectionWrite<TReadModel, TKey>> writes,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        var session = this.store.LightweightSession(IsolationLevel.ReadCommitted);

        await using (session.ConfigureAwait(false))
        {
            try
            {
                var markerId = MartenProcessedProjectionEvent.BuildId(projectionName, eventId);
                var processed = await session.LoadAsync<MartenProcessedProjectionEvent>(markerId, cancellationToken).ConfigureAwait(false);

                if (processed is not null)
                {
                    return;
                }

                var readModelTypeName = typeof(TReadModel).AssemblyQualifiedName ?? typeof(TReadModel).FullName ?? typeof(TReadModel).Name;
                var pending = new Dictionary<string, PendingRow>(StringComparer.Ordinal);
                var loaded = new Dictionary<string, MartenProjectionDocument?>(StringComparer.Ordinal);

                foreach (var write in writes)
                {
                    ArgumentNullException.ThrowIfNull(write);

                    switch (write)
                    {
                        case ProjectionWrite<TReadModel, TKey>.Upsert upsert:
                            ArgumentNullException.ThrowIfNull(upsert.Value);
                            pending[MartenProjectionDocument.BuildId(readModelTypeName, KeyText(upsert.Key))] = new PendingRow(
                                KeyText(upsert.Key),
                                await this.SerializeRowAsync(upsert.Value, cancellationToken).ConfigureAwait(false),
                                null,
                                false,
                                false,
                                false);
                            break;
                        case ProjectionWrite<TReadModel, TKey>.InsertIfAbsent insertIfAbsent:
                            ArgumentNullException.ThrowIfNull(insertIfAbsent.Value);
                            var absentKeyText = KeyText(insertIfAbsent.Key);
                            var absentId = MartenProjectionDocument.BuildId(readModelTypeName, absentKeyText);
                            var stagedDelete = pending.TryGetValue(absentId, out var earlier) && earlier.Deleted;

                            if (earlier is not null && !stagedDelete)
                            {
                                break;
                            }

                            // A staged delete followed by an insert behaves as an upsert; otherwise the row is insert-only.
                            pending[absentId] = new PendingRow(
                                absentKeyText,
                                await this.SerializeRowAsync(insertIfAbsent.Value, cancellationToken).ConfigureAwait(false),
                                null,
                                false,
                                false,
                                !stagedDelete);
                            break;
                        case ProjectionWrite<TReadModel, TKey>.UpsertIfNewer upsertIfNewer:
                            ArgumentNullException.ThrowIfNull(upsertIfNewer.Value);
                            var newerKeyText = KeyText(upsertIfNewer.Key);
                            var newerId = MartenProjectionDocument.BuildId(readModelTypeName, newerKeyText);
                            var storedVersion = await ReadStoredVersionAsync(session, newerId, pending, loaded, cancellationToken).ConfigureAwait(false);

                            if (storedVersion.HasValue && storedVersion.Value >= upsertIfNewer.SourceVersion)
                            {
                                break;
                            }

                            pending[newerId] = new PendingRow(
                                newerKeyText,
                                await this.SerializeRowAsync(upsertIfNewer.Value, cancellationToken).ConfigureAwait(false),
                                upsertIfNewer.SourceVersion,
                                true,
                                false,
                                false);
                            break;
                        case ProjectionWrite<TReadModel, TKey>.Delete delete:
                            var deletedKeyText = KeyText(delete.Key);
                            pending[MartenProjectionDocument.BuildId(readModelTypeName, deletedKeyText)] = new PendingRow(
                                deletedKeyText,
                                null,
                                null,
                                false,
                                true,
                                false);
                            break;
                        case ProjectionWrite<TReadModel, TKey>.DeleteWhere deleteWhere:
                            ArgumentNullException.ThrowIfNull(deleteWhere.Predicate);
                            await this.StageDeleteWhereAsync<TReadModel, TKey>(session, projectionName, readModelTypeName, deleteWhere.Predicate, pending, cancellationToken).ConfigureAwait(false);
                            break;
                        default:
                            throw new InvalidOperationException(
                                $"Projection '{projectionName}' emitted an unknown write of type '{write.GetType().FullName}'.");
                    }
                }

                var now = this.clock.GetUtcNow();

                foreach (var entry in pending)
                {
                    if (entry.Value.Deleted)
                    {
                        session.Delete<MartenProjectionDocument>(entry.Key);
                        continue;
                    }

                    var current = await LoadRowAsync(session, entry.Key, loaded, cancellationToken).ConfigureAwait(false);

                    if (current is null)
                    {
                        session.Insert(new MartenProjectionDocument
                        {
                            Id = entry.Key,
                            ReadModelType = readModelTypeName,
                            KeyText = entry.Value.KeyText,
                            DataJson = entry.Value.DataJson ?? string.Empty,
                            SourceVersion = entry.Value.HasSourceVersion ? entry.Value.SourceVersion : null,
                            Version = 1,
                            CreatedAt = now,
                            UpdatedAt = now
                        });
                    }
                    else if (!entry.Value.InsertOnly)
                    {
                        current.DataJson = entry.Value.DataJson ?? string.Empty;

                        if (entry.Value.HasSourceVersion)
                        {
                            current.SourceVersion = entry.Value.SourceVersion;
                        }

                        current.Version += 1;
                        current.UpdatedAt = now;

                        session.Update(current);
                    }
                }

                session.Insert(new MartenProcessedProjectionEvent
                {
                    Id = markerId,
                    ProjectionName = projectionName,
                    EventId = eventId,
                    ProcessedAt = now
                });

                await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsConcurrencyConflict(exception))
            {
                // A duplicate delivery that lost the marker race finds its marker now and returns as a
                // duplicate. Any other conflict means a concurrent event changed a row under this attempt;
                // the caller retries against the winner with freshly loaded rows.
                if (await this.IsAlreadyProcessedAsync(projectionName, eventId, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                throw new ProjectionConcurrencyException(projectionName, exception);
            }
        }
    }

    /// <summary>
    ///     Applies one stateful projection attempt: claims the event, reloads current rows, runs the pure
    ///     <c>Apply</c> function, and commits the results with the deduplication marker in one transaction.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The read-model key type.</typeparam>
    /// <typeparam name="TEvent">The source event type.</typeparam>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="projection">The pure stateful projection instance.</param>
    /// <param name="message">The event to apply.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous transactional execution.</returns>
    /// <exception cref="ProjectionConcurrencyException">A concurrent writer changed a row under this attempt.</exception>
    private async Task ApplyStatefulAsync<TReadModel, TKey, TEvent>(
        string projectionName,
        string eventId,
        IStatefulProjection<TReadModel, TKey, TEvent> projection,
        TEvent message,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
        where TEvent : notnull
    {
        var session = this.store.LightweightSession(IsolationLevel.ReadCommitted);

        await using (session.ConfigureAwait(false))
        {
            try
            {
                var markerId = MartenProcessedProjectionEvent.BuildId(projectionName, eventId);
                var processed = await session.LoadAsync<MartenProcessedProjectionEvent>(markerId, cancellationToken).ConfigureAwait(false);

                if (processed is not null)
                {
                    return;
                }

                var readModelTypeName = typeof(TReadModel).AssemblyQualifiedName ?? typeof(TReadModel).FullName ?? typeof(TReadModel).Name;
                var keys = projection.KeysFor(message);

                if (keys is null)
                {
                    throw new InvalidOperationException(
                        $"Projection '{projectionName}' returned a null key list for event '{message.GetType().FullName}'. Return an empty list when no rows are affected.");
                }

                var loaded = new Dictionary<string, MartenProjectionDocument?>(StringComparer.Ordinal);
                var chained = new Dictionary<string, TReadModel?>(StringComparer.Ordinal);
                var pending = new Dictionary<string, PendingRow>(StringComparer.Ordinal);

                foreach (var key in keys)
                {
                    ArgumentNullException.ThrowIfNull(key);

                    var keyText = KeyText(key);
                    var rowId = MartenProjectionDocument.BuildId(readModelTypeName, keyText);

                    TReadModel? current;

                    if (chained.TryGetValue(rowId, out var staged))
                    {
                        current = staged;
                    }
                    else
                    {
                        var document = await LoadRowAsync(session, rowId, loaded, cancellationToken).ConfigureAwait(false);
                        current = document is null
                            ? null
                            : await this.DeserializeRowAsync<TReadModel>(document, projectionName, cancellationToken).ConfigureAwait(false);
                    }

                    var next = projection.Apply(key, current, message);

                    if (next is null)
                    {
                        chained[rowId] = null;
                        pending[rowId] = new PendingRow(keyText, null, null, false, true, false);
                        continue;
                    }

                    if (next is IVersionedReadModel nextVersioned &&
                        current is IVersionedReadModel currentVersioned &&
                        nextVersioned.SourceVersion < currentVersioned.SourceVersion)
                    {
                        continue;
                    }

                    chained[rowId] = next;
                    pending[rowId] = new PendingRow(
                        keyText,
                        await this.SerializeRowAsync(next, cancellationToken).ConfigureAwait(false),
                        next is IVersionedReadModel stamped ? stamped.SourceVersion : null,
                        next is IVersionedReadModel,
                        false,
                        false);
                }

                var now = this.clock.GetUtcNow();

                foreach (var entry in pending)
                {
                    if (entry.Value.Deleted)
                    {
                        session.Delete<MartenProjectionDocument>(entry.Key);
                        continue;
                    }

                    var current = await LoadRowAsync(session, entry.Key, loaded, cancellationToken).ConfigureAwait(false);

                    if (current is null)
                    {
                        session.Insert(new MartenProjectionDocument
                        {
                            Id = entry.Key,
                            ReadModelType = readModelTypeName,
                            KeyText = entry.Value.KeyText,
                            DataJson = entry.Value.DataJson ?? string.Empty,
                            SourceVersion = entry.Value.HasSourceVersion ? entry.Value.SourceVersion : null,
                            Version = 1,
                            CreatedAt = now,
                            UpdatedAt = now
                        });
                    }
                    else
                    {
                        current.DataJson = entry.Value.DataJson ?? string.Empty;

                        if (entry.Value.HasSourceVersion)
                        {
                            current.SourceVersion = entry.Value.SourceVersion;
                        }

                        current.Version += 1;
                        current.UpdatedAt = now;

                        session.Update(current);
                    }
                }

                session.Insert(new MartenProcessedProjectionEvent
                {
                    Id = markerId,
                    ProjectionName = projectionName,
                    EventId = eventId,
                    ProcessedAt = now
                });

                await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception exception) when (IsConcurrencyConflict(exception))
            {
                // A duplicate delivery that lost the marker race finds its marker now and returns as a
                // duplicate. Any other conflict is a lost optimistic concurrency race, retried by the caller
                // with freshly reloaded rows.
                if (await this.IsAlreadyProcessedAsync(projectionName, eventId, cancellationToken).ConfigureAwait(false))
                {
                    return;
                }

                throw new ProjectionConcurrencyException(projectionName, exception);
            }
        }
    }

    /// <summary>
    ///     Stages the deletions for one <c>DeleteWhere</c> write against committed rows and rows staged earlier
    ///     in the same write list.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The read-model key type.</typeparam>
    /// <param name="session">The document session carrying this attempt.</param>
    /// <param name="projectionName">The stable projection identifier used for diagnostics.</param>
    /// <param name="readModelTypeName">The assembly-qualified name of the read-model CLR type.</param>
    /// <param name="predicate">The filter expression identifying rows to delete.</param>
    /// <param name="pending">The staged rows collected so far in this attempt.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous delete staging.</returns>
    private async Task StageDeleteWhereAsync<TReadModel, TKey>(
        IDocumentSession session,
        string projectionName,
        string readModelTypeName,
        Expression<Func<TReadModel, bool>> predicate,
        Dictionary<string, PendingRow> pending,
        CancellationToken cancellationToken)
        where TReadModel : class
        where TKey : notnull
    {
        var compiled = predicate.Compile();
        var query = session.Query<MartenProjectionDocument>()
            .Where(document => document.ReadModelType == readModelTypeName);
        var committed = query is global::Marten.Linq.IMartenQueryable<MartenProjectionDocument>
            ? await global::Marten.QueryableExtensions.ToListAsync(query, cancellationToken).ConfigureAwait(false)
            : (IReadOnlyList<MartenProjectionDocument>) query.ToList();

        foreach (var document in committed)
        {
            var current = await this.DeserializeRowAsync<TReadModel>(document, projectionName, cancellationToken).ConfigureAwait(false);

            if (current is not null && compiled(current))
            {
                pending[document.Id] = new PendingRow(document.KeyText, null, null, false, true, false);
            }
        }

        foreach (var entry in pending.ToArray())
        {
            if (entry.Value.Deleted || entry.Value.DataJson is null)
            {
                continue;
            }

            var staged = await this.DeserializeRowAsync<TReadModel>(
                new MartenProjectionDocument { DataJson = entry.Value.DataJson },
                projectionName,
                cancellationToken).ConfigureAwait(false);

            if (staged is not null && compiled(staged))
            {
                pending[entry.Key] = new PendingRow(entry.Value.KeyText, null, null, false, true, false);
            }
        }
    }

    /// <summary>
    ///     Reads the monotonic source version guarding one read-model row, preferring the version staged earlier
    ///     in the same write list.
    /// </summary>
    /// <param name="session">The document session carrying this attempt.</param>
    /// <param name="rowId">The read-model row document identity.</param>
    /// <param name="pending">The staged rows collected so far in this attempt.</param>
    /// <param name="loaded">The rows loaded so far in this attempt, keyed by document identity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stored version when one was recorded, or <see langword="null" /> when the row is unversioned.</returns>
    private static async Task<long?> ReadStoredVersionAsync(
        IDocumentSession session,
        string rowId,
        Dictionary<string, PendingRow> pending,
        Dictionary<string, MartenProjectionDocument?> loaded,
        CancellationToken cancellationToken)
    {
        if (pending.TryGetValue(rowId, out var staged))
        {
            // A deletion clears the guard, like removing the row clears it in memory; an unconditional upsert
            // leaves the stored guard untouched, so only a staged version answers without a load.
            if (staged.Deleted)
            {
                return null;
            }

            if (staged.HasSourceVersion)
            {
                return staged.SourceVersion;
            }
        }

        var document = await LoadRowAsync(session, rowId, loaded, cancellationToken).ConfigureAwait(false);
        return document?.SourceVersion;
    }

    /// <summary>
    ///     Loads one read-model row document, returning the row loaded earlier in this attempt when present.
    /// </summary>
    /// <param name="session">The document session carrying this attempt.</param>
    /// <param name="rowId">The read-model row document identity.</param>
    /// <param name="loaded">The rows loaded so far in this attempt, keyed by document identity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The stored row, or <see langword="null" /> when absent.</returns>
    private static async Task<MartenProjectionDocument?> LoadRowAsync(
        IDocumentSession session,
        string rowId,
        Dictionary<string, MartenProjectionDocument?> loaded,
        CancellationToken cancellationToken)
    {
        if (loaded.TryGetValue(rowId, out var cached))
        {
            return cached;
        }

        var document = await session.LoadAsync<MartenProjectionDocument>(rowId, cancellationToken).ConfigureAwait(false);
        loaded[rowId] = document;
        return document;
    }

    /// <summary>
    ///     Deserializes one stored read-model payload to its CLR type.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <param name="document">The stored row carrying the payload.</param>
    /// <param name="projectionName">The stable projection name used for diagnostics.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The deserialized read-model value.</returns>
    private async Task<TReadModel?> DeserializeRowAsync<TReadModel>(
        MartenProjectionDocument document,
        string projectionName,
        CancellationToken cancellationToken)
        where TReadModel : class
    {
        var state = await this.serializer.DeserializeAsync(typeof(TReadModel), document.DataJson, cancellationToken).ConfigureAwait(false);

        if (state is not TReadModel typed)
        {
            throw new MessageSerializationException(
                typeof(TReadModel),
                "deserialized",
                new InvalidCastException(
                    $"Projection '{projectionName}' stored row '{document.Id}' deserialized to '{state?.GetType().FullName ?? "null"}' but '{typeof(TReadModel).FullName}' was requested."));
        }

        return typed;
    }

    /// <summary>
    ///     Serializes one read-model value to its stored payload.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <param name="value">The read-model value to store.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The serialized payload.</returns>
    private async Task<string> SerializeRowAsync<TReadModel>(TReadModel value, CancellationToken cancellationToken)
        where TReadModel : class
    {
        return await this.serializer.SerializeAsync(value, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Checks whether one event was already processed by one projection on a fresh query session.
    /// </summary>
    /// <param name="projectionName">The stable projection identifier used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><see langword="true" /> when the deduplication marker is committed.</returns>
    private async Task<bool> IsAlreadyProcessedAsync(string projectionName, string eventId, CancellationToken cancellationToken)
    {
        var session = this.store.QuerySession();

        await using (session.ConfigureAwait(false))
        {
            var marker = await session
                .LoadAsync<MartenProcessedProjectionEvent>(
                    MartenProcessedProjectionEvent.BuildId(projectionName, eventId),
                    cancellationToken)
                .ConfigureAwait(false);

            return marker is not null;
        }
    }

    /// <summary>
    ///     Maps one read-model primary key to the deterministic key text stored on its row document.
    /// </summary>
    /// <typeparam name="TKey">The read-model key type.</typeparam>
    /// <param name="key">The primary key of the row.</param>
    /// <returns>The key text stored as <see cref="MartenProjectionDocument.KeyText" />.</returns>
    /// <remarks>
    ///     A plain string key stays as its text, and a scalar key keeps its invariant text, matching the key
    ///     text written before composite encoding existed. Array and tuple keys decompose into
    ///     <see cref="EncodeComponent" /> segments instead: without that, every array key collapsed to the same
    ///     type name text, and a tuple key joined its components with commas, so the tuples
    ///     <c>("a, b", "c")</c> and <c>("a", "b, c")</c> collided on one row.
    /// </remarks>
    private static string KeyText<TKey>(TKey key)
        where TKey : notnull
    {
        if (key is string text)
        {
            return text;
        }

        if (key is Array or ITuple)
        {
            return EncodeComponent(key);
        }

        return Convert.ToString(key, CultureInfo.InvariantCulture) ?? key.ToString() ?? string.Empty;
    }

    /// <summary>
    ///     Encodes one key component as a self-delimiting, type-tagged segment.
    /// </summary>
    /// <param name="value">The key component to encode, or <see langword="null" /> for an absent component.</param>
    /// <returns>The encoded component segment.</returns>
    /// <remarks>
    ///     String and other scalar payloads carry their length, arrays and tuples carry their component count and
    ///     nest their encoded components, and every other scalar carries its type name beside its payload length.
    ///     Concatenated segments therefore decode unambiguously, so distinct component lists never produce the
    ///     same key text.
    /// </remarks>
    private static string EncodeComponent(object? value)
    {
        switch (value)
        {
            case null:
                return "N";
            case string text:
                return string.Concat("S", text.Length.ToString(CultureInfo.InvariantCulture), ":", text);
            case bool flag:
                return flag ? "B1" : "B0";
            case Guid guid:
                return string.Concat("G", guid.ToString("D"));
            case Array array:
                var arrayBuilder = new StringBuilder();
                arrayBuilder.Append('A').Append(array.Length.ToString(CultureInfo.InvariantCulture)).Append('[');

                foreach (var item in array)
                {
                    arrayBuilder.Append(EncodeComponent(item));
                }

                arrayBuilder.Append(']');
                return arrayBuilder.ToString();
            case ITuple tuple:
                var tupleBuilder = new StringBuilder();
                tupleBuilder.Append('T').Append(tuple.Length.ToString(CultureInfo.InvariantCulture)).Append('[');

                for (var index = 0; index < tuple.Length; index++)
                {
                    tupleBuilder.Append(EncodeComponent(tuple[index]));
                }

                tupleBuilder.Append(']');
                return tupleBuilder.ToString();
            default:
                var typeName = value.GetType().FullName ?? value.GetType().Name;
                var payload = value is IFormattable formattable
                    ? formattable.ToString(null, CultureInfo.InvariantCulture)
                    : Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;

                return string.Concat(
                    "V",
                    typeName.Length.ToString(CultureInfo.InvariantCulture),
                    ":",
                    typeName,
                    payload.Length.ToString(CultureInfo.InvariantCulture),
                    ":",
                    payload);
        }
    }

    /// <summary>
    ///     Decides whether a failure a save session raised is a lost projection write race worth mapping.
    /// </summary>
    /// <param name="exception">The failure a save session raised, whatever wrapper Marten put around it.</param>
    /// <returns><see langword="true" /> when the chain reports a Marten concurrency or existence conflict.</returns>
    private static bool IsConcurrencyConflict(Exception exception)
    {
        foreach (var current in EnumerateExceptions(exception))
        {
            if (current is ConcurrencyException or
                ConcurrentUpdateException or
                DocumentAlreadyExistsException)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Enumerates an exception, its inner exceptions, and every exception an <see cref="AggregateException" />
    ///     carries, depth first.
    /// </summary>
    /// <param name="exception">The exception to start from.</param>
    /// <returns>Every exception reachable from <paramref name="exception" />.</returns>
    /// <remarks>
    ///     A batched commit can report several failures in one <see cref="AggregateException" />, and its
    ///     <see cref="Exception.InnerException" /> is only the first of them, so walking that chain alone can miss
    ///     the storage error that matters.
    /// </remarks>
    private static IEnumerable<Exception> EnumerateExceptions(Exception exception)
    {
        var pending = new Stack<Exception>();
        pending.Push(exception);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            yield return current;

            if (current is AggregateException aggregate)
            {
                for (var index = aggregate.InnerExceptions.Count - 1; index >= 0; index--)
                {
                    pending.Push(aggregate.InnerExceptions[index]);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }
    }

    /// <summary>
    ///     One staged read-model row: its key text, serialized payload, version guard, deletion marker, and insert-only marker.
    /// </summary>
    /// <param name="KeyText">The deterministic key text mapped from the read-model primary key.</param>
    /// <param name="DataJson">The serialized read-model payload, or <see langword="null" /> for a deletion.</param>
    /// <param name="SourceVersion">The staged monotonic source version, when a version-guarded write set one.</param>
    /// <param name="HasSourceVersion">The value indicating whether <paramref name="SourceVersion" /> replaces the stored guard.</param>
    /// <param name="Deleted">The value indicating whether the row is deleted by this attempt.</param>
    /// <param name="InsertOnly">The value indicating whether an existing row is kept instead of replaced.</param>
    private sealed record PendingRow(string KeyText, string? DataJson, long? SourceVersion, bool HasSourceVersion, bool Deleted, bool InsertOnly);
}
