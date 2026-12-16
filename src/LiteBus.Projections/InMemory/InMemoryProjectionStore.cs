using System;
using System.Collections.Generic;
using System.Linq;
using LiteBus.Projections.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Thread-safe in-memory read-model storage for unit tests and local development.
/// </summary>
/// <remarks>
///     <para>
///         A test double, and only a test double. It forgets everything when the process restarts and it is
///         per-process, so it proves projection logic, not durability. Durable adapters in
///         <c>LiteBus.Projections.Storage.*</c> provide the same semantics against a real database.
///     </para>
///     <para>
///         Every public method is atomic on its own. <see cref="InMemoryProjectionRunner" /> composes several
///         calls under <see cref="SyncRoot" />, so a deduplication claim and its writes commit as one unit, the
///         in-memory equivalent of claiming <c>(EventId, ProjectionName)</c> inside the read-model transaction.
///         The lock is re-entrant, so holding <see cref="SyncRoot" /> and calling a public method is safe.
///     </para>
///     <para>
///         Members are virtual so tests can simulate optimistic concurrency conflicts the single lock would
///         otherwise never produce.
///     </para>
/// </remarks>
public class InMemoryProjectionStore
{
    /// <summary>
    ///     Guards rows, versions, and processed-event tracking so one transaction commits atomically.
    /// </summary>
    private readonly object _sync = new();

    /// <summary>
    ///     The read-model rows keyed by read-model type and primary key.
    /// </summary>
    private readonly Dictionary<RowKey, object?> _rows = new();

    /// <summary>
    ///     The last applied monotonic source version per read-model row.
    /// </summary>
    private readonly Dictionary<RowKey, long> _versions = new();

    /// <summary>
    ///     The processed events keyed by projection name and event identifier.
    /// </summary>
    private readonly HashSet<ProcessedKey> _processed = new();

    /// <summary>
    ///     Gets the lock that makes one projection transaction atomic.
    /// </summary>
    /// <value>The monitor that guards rows, versions, and processed-event tracking.</value>
    internal object SyncRoot => _sync;

    /// <summary>
    ///     Captures copies of every row, source version, and processed marker for one transaction attempt.
    /// </summary>
    /// <returns>An opaque snapshot that <see cref="RestoreSnapshot" /> puts back when the attempt fails.</returns>
    internal object CaptureSnapshot()
    {
        lock (_sync)
        {
            return new TransactionSnapshot(
                new Dictionary<RowKey, object?>(_rows),
                new Dictionary<RowKey, long>(_versions),
                new HashSet<ProcessedKey>(_processed));
        }
    }

    /// <summary>
    ///     Puts back the rows, source versions, and processed markers captured by <see cref="CaptureSnapshot" />.
    /// </summary>
    /// <param name="snapshot">The snapshot taken at the start of the failed attempt.</param>
    internal void RestoreSnapshot(object snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        var state = (TransactionSnapshot) snapshot;

        lock (_sync)
        {
            _rows.Clear();

            foreach (var pair in state.Rows)
            {
                _rows[pair.Key] = pair.Value;
            }

            _versions.Clear();

            foreach (var pair in state.Versions)
            {
                _versions[pair.Key] = pair.Value;
            }

            _processed.Clear();

            foreach (var marker in state.Processed)
            {
                _processed.Add(marker);
            }
        }
    }

    /// <summary>
    ///     Determines whether an event has already been processed by a projection.
    /// </summary>
    /// <param name="projectionName">The stable projection name.</param>
    /// <param name="eventId">The unique event identifier.</param>
    /// <returns><see langword="true" /> when already processed; otherwise, <see langword="false" />.</returns>
    public virtual bool IsProcessed(string projectionName, string eventId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);

        lock (_sync)
        {
            return _processed.Contains(new ProcessedKey(projectionName, eventId));
        }
    }

    /// <summary>
    ///     Claims one event for one projection.
    /// </summary>
    /// <param name="projectionName">The stable projection name.</param>
    /// <param name="eventId">The unique event identifier.</param>
    /// <returns><see langword="true" /> on the first claim; <see langword="false" /> when already processed.</returns>
    public virtual bool TryMarkProcessed(string projectionName, string eventId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectionName);
        ArgumentException.ThrowIfNullOrWhiteSpace(eventId);

        lock (_sync)
        {
            return _processed.Add(new ProcessedKey(projectionName, eventId));
        }
    }

    /// <summary>
    ///     Loads one read-model row by key.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="key">The key of the row to load.</param>
    /// <returns>The stored row, or <see langword="null" /> when absent.</returns>
    public virtual TReadModel? Load<TReadModel, TKey>(TKey key)
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);

        lock (_sync)
        {
            return _rows.TryGetValue(new RowKey(typeof(TReadModel), key), out var value) ? (TReadModel?) value : null;
        }
    }

    /// <summary>
    ///     Inserts or unconditionally replaces one read-model row.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="key">The key of the row to store.</param>
    /// <param name="value">The read-model value to store.</param>
    /// <remarks>
    ///     When <paramref name="value" /> implements <see cref="IVersionedReadModel" />, its source version stamps
    ///     the guard for the row, replacing any version an earlier write recorded. The next
    ///     <see cref="TryUpsertIfNewer{TReadModel, TKey}" /> write therefore compares against this version, so an
    ///     unconditional write carrying a stale version still resets the guard. The durable adapters apply the
    ///     same rule.
    /// </remarks>
    public virtual void Upsert<TReadModel, TKey>(TKey key, TReadModel value)
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);

        lock (_sync)
        {
            var rowKey = new RowKey(typeof(TReadModel), key);
            _rows[rowKey] = value;

            if (value is IVersionedReadModel versioned)
            {
                _versions[rowKey] = versioned.SourceVersion;
            }
        }
    }

    /// <summary>
    ///     Inserts one read-model row only when no row exists at the key, so a redelivered event never overwrites later state.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="key">The key of the row to insert.</param>
    /// <param name="value">The read-model value to store when the key is free.</param>
    /// <returns><see langword="true" /> when the row was inserted; <see langword="false" /> when a row already exists.</returns>
    /// <remarks>
    ///     A successful insert of a value that implements <see cref="IVersionedReadModel" /> stamps the guard for
    ///     the row with the value source version, so a later <see cref="TryUpsertIfNewer{TReadModel, TKey}" />
    ///     write compares against it. A refused insert leaves the existing row and its version untouched. The
    ///     durable adapters apply the same rule.
    /// </remarks>
    public virtual bool TryInsertIfAbsent<TReadModel, TKey>(TKey key, TReadModel value)
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);

        lock (_sync)
        {
            var rowKey = new RowKey(typeof(TReadModel), key);

            if (_rows.ContainsKey(rowKey))
            {
                return false;
            }

            _rows[rowKey] = value;

            if (value is IVersionedReadModel versioned)
            {
                _versions[rowKey] = versioned.SourceVersion;
            }

            return true;
        }
    }

    /// <summary>
    ///     Inserts or replaces one read-model row and records its monotonic source version.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="key">The key of the row to store.</param>
    /// <param name="value">The read-model value to store.</param>
    /// <param name="sourceVersion">The monotonic source version applied to this row.</param>
    public virtual void UpsertVersioned<TReadModel, TKey>(TKey key, TReadModel value, long sourceVersion)
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);

        lock (_sync)
        {
            var rowKey = new RowKey(typeof(TReadModel), key);
            _rows[rowKey] = value;
            _versions[rowKey] = sourceVersion;
        }
    }

    /// <summary>
    ///     Inserts or replaces one read-model row only when the incoming version is strictly newer.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="key">The key of the row to store.</param>
    /// <param name="value">The read-model value to store.</param>
    /// <param name="sourceVersion">The monotonic source version guarding against out-of-order regression.</param>
    /// <returns><see langword="true" /> when the row was written; <see langword="false" /> when skipped as stale.</returns>
    public virtual bool TryUpsertIfNewer<TReadModel, TKey>(TKey key, TReadModel value, long sourceVersion)
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);
        ArgumentNullException.ThrowIfNull(value);

        lock (_sync)
        {
            var rowKey = new RowKey(typeof(TReadModel), key);

            if (_versions.TryGetValue(rowKey, out var stored) && stored >= sourceVersion)
            {
                return false;
            }

            _rows[rowKey] = value;
            _versions[rowKey] = sourceVersion;
            return true;
        }
    }

    /// <summary>
    ///     Reads the last applied monotonic source version for one read-model row.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="key">The key of the row to inspect.</param>
    /// <param name="sourceVersion">When this method returns, the stored version when present.</param>
    /// <returns><see langword="true" /> when a version was recorded for the row.</returns>
    public virtual bool TryGetVersion<TReadModel, TKey>(TKey key, out long sourceVersion)
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);

        lock (_sync)
        {
            return _versions.TryGetValue(new RowKey(typeof(TReadModel), key), out sourceVersion);
        }
    }

    /// <summary>
    ///     Deletes one read-model row when present.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="key">The key of the row to delete.</param>
    /// <returns><see langword="true" /> when a row was removed.</returns>
    public virtual bool Remove<TReadModel, TKey>(TKey key)
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(key);

        lock (_sync)
        {
            var rowKey = new RowKey(typeof(TReadModel), key);
            _versions.Remove(rowKey);
            return _rows.Remove(rowKey);
        }
    }

    /// <summary>
    ///     Deletes every read-model row of one type that matches a predicate.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <param name="predicate">The filter identifying rows to delete.</param>
    /// <returns>The number of rows removed.</returns>
    public virtual int RemoveWhere<TReadModel, TKey>(Func<TReadModel, bool> predicate)
        where TReadModel : class
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(predicate);

        lock (_sync)
        {
            var matches = _rows
                .Where(pair => pair.Key.ReadModelType == typeof(TReadModel) && pair.Value is TReadModel value && predicate(value))
                .Select(pair => pair.Key)
                .ToArray();

            foreach (var match in matches)
            {
                _rows.Remove(match);
                _versions.Remove(match);
            }

            return matches.Length;
        }
    }

    /// <summary>
    ///     Captures every stored row of one read-model type for test comparison.
    /// </summary>
    /// <typeparam name="TReadModel">The read-model document or row type.</typeparam>
    /// <typeparam name="TKey">The primary key type of the read model.</typeparam>
    /// <returns>The stored rows keyed by primary key.</returns>
    public virtual IReadOnlyList<KeyValuePair<TKey, TReadModel>> Snapshot<TReadModel, TKey>()
        where TReadModel : class
        where TKey : notnull
    {
        lock (_sync)
        {
            return _rows
                .Where(pair => pair.Key.ReadModelType == typeof(TReadModel) && pair.Value is TReadModel)
                .Select(pair => new KeyValuePair<TKey, TReadModel>((TKey) pair.Key.Key, (TReadModel) pair.Value!))
                .ToArray();
        }
    }

    /// <summary>
    ///     One stored read-model row identity: its read-model type and primary key.
    /// </summary>
    /// <param name="ReadModelType">The read-model document or row type.</param>
    /// <param name="Key">The primary key of the row.</param>
    private sealed record RowKey(Type ReadModelType, object Key);

    /// <summary>
    ///     One processed event identity: the projection name and the event identifier.
    /// </summary>
    /// <param name="ProjectionName">The stable projection name.</param>
    /// <param name="EventId">The unique event identifier.</param>
    private sealed record ProcessedKey(string ProjectionName, string EventId);

    /// <summary>
    ///     One captured transaction state: copies of the rows, source versions, and processed markers.
    /// </summary>
    /// <param name="Rows">The read-model rows at capture time, keyed by read-model type and primary key.</param>
    /// <param name="Versions">The monotonic source versions at capture time.</param>
    /// <param name="Processed">The processed-event markers at capture time.</param>
    private sealed record TransactionSnapshot(
        Dictionary<RowKey, object?> Rows,
        Dictionary<RowKey, long> Versions,
        HashSet<ProcessedKey> Processed);
}
