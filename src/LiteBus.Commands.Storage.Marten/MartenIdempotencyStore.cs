using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using Marten;
using Marten.Exceptions;
using Npgsql;

namespace LiteBus.Commands.Storage.Marten;

/// <summary>
///     Marten-backed idempotency store with serializable claim sessions on one document per key.
/// </summary>
/// <remarks>
///     <para>
///         Every call opens its own short serializable session from <see cref="IDocumentStore" /> and commits it
///         before returning. A granted claim is therefore not atomic with the writes the handler applies: a crash
///         between the claim commit and the handler commit leaves the key claimed for work that never happened.
///         The store implements <see cref="ISeparatelyCommittedIdempotencyStore" />, so LiteBus settles its keys
///         after the unit of work commits.
///     </para>
///     <para>
///         The document identity is the key and the session is serializable, so the storage engine refuses the
///         loser of a claim race. The store retries that failure against the winner, so two concurrent claims
///         never both grant. Any other failure propagates to the caller.
///     </para>
///     <para>
///         An unsettled claim older than <see cref="MartenIdempotencyStoreOptions.ClaimTimeout" /> may be taken
///         over by a new claimant. Every grant carries a token fenced into the document, and a settle lands only
///         while the document still carries it, so a late completion or release after a takeover is a no-op.
///         Keep the timeout longer than the longest mediation that claims through the store.
///     </para>
///     <para>
///         The store holds no mutable state and opens a new session per call, so one singleton instance serves
///         every mediation and is safe for concurrent use.
///     </para>
/// </remarks>
public sealed class MartenIdempotencyStore : ISeparatelyCommittedIdempotencyStore
{
    private readonly IDocumentStore _documentStore;

    private readonly MartenIdempotencyStoreOptions _options;

    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Creates the store over the application-owned document store with the supplied claim timeout options.
    /// </summary>
    /// <param name="documentStore">Application-owned Marten document store that opens one session per call.</param>
    /// <param name="options">Claim timeout options, or <see langword="null" /> for the defaults.</param>
    /// <param name="timeProvider">Clock that stamps claims, or <see langword="null" /> for <see cref="TimeProvider.System" />.</param>
    /// <exception cref="ArgumentNullException"><paramref name="documentStore" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="options" /> carries a claim timeout that is zero or negative.</exception>
    public MartenIdempotencyStore(
        IDocumentStore documentStore,
        MartenIdempotencyStoreOptions? options = null,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(documentStore);

        options ??= new MartenIdempotencyStoreOptions();
        options.Validate();

        _documentStore = documentStore;
        _options = options;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    /// <inheritdoc />
    public async Task<IdempotencyClaim> TryClaimAsync(string key, string? fingerprint, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        // A lost race retries against the winner, which by then is committed and readable: a new-key race lands as a
        // unique violation, a takeover race as a serialization failure. The loop ends when a session commits, and the
        // cancellation check keeps a cancelled mediation from claiming forever under contention.
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var session = await _documentStore.LightweightSerializableSessionAsync(cancellationToken).ConfigureAwait(false);

                await using (session.ConfigureAwait(false))
                {
                    var now = _timeProvider.GetUtcNow();
                    var existing = await session.LoadAsync<MartenIdempotencyRecord>(key, cancellationToken).ConfigureAwait(false);

                    if (existing is null)
                    {
                        var granted = Guid.NewGuid().ToString("N");

                        session.Store(new MartenIdempotencyRecord
                        {
                            Id = key,
                            Fingerprint = fingerprint,
                            ClaimedAt = now,
                            ClaimToken = granted
                        });

                        await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                        return IdempotencyClaim.Granted(granted);
                    }

                    if (existing.IsCompleted)
                    {
                        return FingerprintsMatch(existing.Fingerprint, fingerprint)
                            ? IdempotencyClaim.AlreadyCompleted(existing.Payload)
                            : IdempotencyClaim.FingerprintMismatch;
                    }

                    if (now - existing.ClaimedAt <= _options.ClaimTimeout)
                    {
                        return IdempotencyClaim.InFlight;
                    }

                    var taken = Guid.NewGuid().ToString("N");
                    existing.Fingerprint = fingerprint;
                    existing.ClaimedAt = now;
                    existing.ClaimToken = taken;
                    session.Store(existing);

                    await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    return IdempotencyClaim.Granted(taken);
                }
            }
            catch (Exception exception) when (IsClaimConflict(exception))
            {
                // Another claimant committed first; the next pass reads the winner.
            }
        }
    }

    /// <inheritdoc />
    public async Task CompleteAsync(string key, string claimToken, string? payload, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(claimToken);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var session = await _documentStore.LightweightSerializableSessionAsync(cancellationToken).ConfigureAwait(false);

                await using (session.ConfigureAwait(false))
                {
                    var now = _timeProvider.GetUtcNow();
                    var existing = await session.LoadAsync<MartenIdempotencyRecord>(key, cancellationToken).ConfigureAwait(false);

                    // Only the holder completes. A completion for a missing document, or one carrying a token the
                    // document no longer carries after a takeover, stores nothing instead of marking the new
                    // claimant's work applied or leaving an applied document with no fingerprint behind.
                    if (existing is not null &&
                        string.Equals(existing.ClaimToken, claimToken, StringComparison.Ordinal))
                    {
                        existing.IsCompleted = true;
                        existing.Payload = payload;
                        existing.CompletedAt = now;
                        session.Store(existing);
                        await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    }

                    return;
                }
            }
            catch (Exception exception) when (IsClaimConflict(exception))
            {
                // A concurrent claimant or takeover committed first; the next pass re-reads before deciding.
            }
        }
    }

    /// <inheritdoc />
    public async Task ReleaseAsync(string key, string claimToken, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(claimToken);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                var session = await _documentStore.LightweightSerializableSessionAsync(cancellationToken).ConfigureAwait(false);

                await using (session.ConfigureAwait(false))
                {
                    var existing = await session.LoadAsync<MartenIdempotencyRecord>(key, cancellationToken).ConfigureAwait(false);

                    // Only an unsettled claim still carrying the token is removed, and the serializable session makes
                    // the read and the delete atomic: a completion racing this delete fails one side with a conflict,
                    // and the retry re-reads. A late release from a superseded claimant cannot free the new
                    // claimant's live claim.
                    if (existing is { IsCompleted: false } &&
                        string.Equals(existing.ClaimToken, claimToken, StringComparison.Ordinal))
                    {
                        session.Delete<MartenIdempotencyRecord>(key);
                        await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
                    }

                    return;
                }
            }
            catch (Exception exception) when (IsClaimConflict(exception))
            {
                // A concurrent settle committed first; the next pass re-reads before deciding to delete.
            }
        }
    }

    private static bool FingerprintsMatch(string? stored, string? incoming)
    {
        return stored is null || incoming is null || string.Equals(stored, incoming, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Decides whether a failure a claim session raised is a lost claim race worth retrying.
    /// </summary>
    /// <param name="exception">The failure a claim session raised, whatever wrapper Marten put around it.</param>
    /// <returns><see langword="true" /> when a storage error in the chain reports a claim conflict state.</returns>
    internal static bool IsClaimConflict(Exception exception)
    {
        foreach (var current in EnumerateExceptions(exception))
        {
            if (current is PostgresException postgres && IsClaimConflictState(postgres.SqlState))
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

    private static bool IsClaimConflictState(string sqlState)
    {
        return sqlState is "23505" or "40001" or "40P01";
    }
}
