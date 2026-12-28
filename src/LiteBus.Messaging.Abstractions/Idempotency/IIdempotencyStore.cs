using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Remembers which idempotency keys have been applied.
/// </summary>
/// <remarks>
///     <para>
///         LiteBus decides when a key is claimed and settled. The store decides where the key is remembered and how
///         the claim stays atomic: insert the key and treat a primary-key violation as the refusal. Reading first and
///         then writing loses the race between two concurrent deliveries.
///     </para>
///     <para>
///         Claim through the same unit of work the handler writes through, so the claim and the work commit together
///         (see <see cref="HandlerPriorities.UnitOfWork" />). A store that commits on its own connection implements
///         <see cref="ISeparatelyCommittedIdempotencyStore" />; LiteBus settles its keys after the unit of work commits
///         so a failed commit releases the key. A store without the marker settles inside the transaction, before the
///         commit.
///     </para>
///     <para>
///         Applied keys never expire through this contract; retention is the application's concern. An unsettled claim
///         is taken over for a new caller once it is older than the store's claim timeout. Every granted claim carries
///         the token <see cref="TryClaimAsync" /> returns, and the store acts only while the stored claim still carries
///         that token, so a late settle from a superseded claimant is a no-op.
///     </para>
/// </remarks>
/// <example>
///     <code><![CDATA[
/// var claim = await store.TryClaimAsync("payments:pay-1842", "EUR:129.00", cancellationToken);
///
/// if (claim.Outcome == IdempotencyClaimOutcome.Granted)
/// {
///     await store.CompleteAsync("payments:pay-1842", claim.ClaimToken!, null, cancellationToken);
/// }
/// ]]></code>
/// </example>
public interface IIdempotencyStore
{
    /// <summary>
    ///     Attempts to claim a key for a message about to run.
    /// </summary>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="fingerprint">
    ///     The fingerprint of the message content, or <see langword="null" /> when the declaration selects none. A new
    ///     key is claimed with its fingerprint. An applied key answers
    ///     <see cref="IdempotencyClaimOutcome.AlreadyCompleted" /> when the fingerprint matches or either fingerprint is
    ///     <see langword="null" />, and <see cref="IdempotencyClaimOutcome.FingerprintMismatch" /> when both are
    ///     non-null and differ.
    /// </param>
    /// <param name="cancellationToken">Cancels the claim attempt before it completes.</param>
    /// <returns>
    ///     <see cref="IdempotencyClaimOutcome.Granted" /> with the token fencing the claim when the caller now holds
    ///     the key, either because the key was new or because an unsettled claim older than the store's claim timeout
    ///     was taken over; <see cref="IdempotencyClaimOutcome.AlreadyCompleted" /> with the recorded result when the key
    ///     was already applied; <see cref="IdempotencyClaimOutcome.InFlight" /> when another delivery holds the key and
    ///     has not settled yet; <see cref="IdempotencyClaimOutcome.FingerprintMismatch" /> when the key was applied with
    ///     different content.
    /// </returns>
    Task<IdempotencyClaim> TryClaimAsync(string key, string? fingerprint, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Marks a claimed key as applied, recording the result when the declaration asked for it to be replayed.
    /// </summary>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="claimToken">The token fencing the granted claim, returned with the grant.</param>
    /// <param name="payload">The serialized result to replay to a repeat, or <see langword="null" /> to record none.</param>
    /// <param name="cancellationToken">Cancels recording the applied key before the write completes.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    /// <remarks>
    ///     The write lands only while the stored claim still carries <paramref name="claimToken" />. A settle for a
    ///     key that is missing, applied under another token, or taken over since the grant is a no-op: completing must
    ///     never insert an applied row for a key the caller does not hold, because that row would carry no fingerprint
    ///     and silently disable mismatch checks for later repeats.
    /// </remarks>
    Task CompleteAsync(string key, string claimToken, string? payload, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Releases a claimed key whose message did not succeed, so the work can be attempted again.
    /// </summary>
    /// <param name="key">The scoped idempotency key.</param>
    /// <param name="claimToken">The token fencing the granted claim, returned with the grant.</param>
    /// <param name="cancellationToken">Cancels releasing the claim before the write completes.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    /// <remarks>
    ///     Without this a transient failure would burn the key, and the retry would be answered as already applied.
    ///     The delete lands only while the stored claim is still
    ///     unsettled and still carries <paramref name="claimToken" />, so a late release from a superseded claimant
    ///     cannot free the new claimant's live claim.
    /// </remarks>
    Task ReleaseAsync(string key, string claimToken, CancellationToken cancellationToken = default);
}
