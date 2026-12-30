using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Auditing.Abstractions;

/// <summary>
///     Operates on a hash-chained audit trail: verification, checkpoints, segments, and erasure.
/// </summary>
/// <remarks>
///     A storage adapter that writes a hash chain implements this contract, so operational code verifies, anchors,
///     lists, and erases segments the same way on every store.
/// </remarks>
/// <example>
///     Verify an orders segment, cut a checkpoint, and erase segments on a customer request:
///     <code>
///         AuditChainVerification verification = await auditChain.VerifyAsync("orders-2026");
///         AuditCheckpoint checkpoint = await auditChain.CutCheckpointAsync("orders-2026");
///         int erased = await auditChain.EraseAsync(filter, "customer erasure request");
///     </code>
/// </example>
public interface IAuditChain
{
    /// <summary>
    ///     Verifies one segment and compares it against its latest checkpoint.
    /// </summary>
    /// <param name="segment">The segment to verify.</param>
    /// <param name="cancellationToken">Cancels verification before every break is reported.</param>
    /// <returns>Every break found, the head, and the checkpoint comparison.</returns>
    /// <exception cref="ArgumentException"><paramref name="segment" /> is null, empty, or whitespace.</exception>
    Task<AuditChainVerification> VerifyAsync(string segment, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Verifies one segment against every configured checkpoint source, streaming records by pages.
    /// </summary>
    /// <param name="request">The segment and the thresholds to verify it with.</param>
    /// <param name="cancellationToken">Cancels verification before every break is reported.</param>
    /// <returns>Every break found, the head, and one comparison per source.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="request" /> carries a null, empty, or whitespace segment.</exception>
    Task<AuditChainVerification> VerifyAsync(
        AuditChainVerificationRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Trusts an anchored checkpoint and verifies only the records after it.
    /// </summary>
    /// <param name="segment">The segment to verify.</param>
    /// <param name="checkpointId">The identifier of the trusted checkpoint.</param>
    /// <param name="cancellationToken">Cancels verification before every break is reported.</param>
    /// <returns>Every break found after the checkpoint, the head, and the checkpoint comparison.</returns>
    /// <exception cref="ArgumentException">
    ///     <paramref name="segment" /> is null, empty, or whitespace, or <paramref name="checkpointId" /> is empty.
    /// </exception>
    Task<AuditChainVerification> VerifyFromAsync(
        string segment,
        Guid checkpointId,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Lists the segments matching a filter.
    /// </summary>
    /// <param name="filter">The segments to list.</param>
    /// <param name="cancellationToken">Cancels the listing enumeration.</param>
    /// <returns>The matching segment summaries.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="filter" /> is <see langword="null" />.</exception>
    IAsyncEnumerable<AuditSegmentSummary> ListSegmentsAsync(
        AuditSegmentFilter filter,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Lists the stored checkpoints still waiting for publication.
    /// </summary>
    /// <param name="cancellationToken">Cancels the listing enumeration.</param>
    /// <returns>The checkpoints whose publish state is <see cref="CheckpointPublishState.Pending" />.</returns>
    IAsyncEnumerable<AuditCheckpoint> ListUnpublishedCheckpointsAsync(
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Deletes the records, heads, and stored checkpoints matching a filter, and publishes nothing by default.
    /// </summary>
    /// <param name="filter">The segments to erase.</param>
    /// <param name="reason">Why the segments are erased, recorded with the erasure notice when notices are on.</param>
    /// <param name="cancellationToken">Cancels erasure before any matching segment is deleted.</param>
    /// <returns>The number of segments erased.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="filter" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="reason" /> is null, empty, or whitespace.</exception>
    /// <remarks>
    ///     Erasure is a different legal act from expiry: expiry keeps a final checkpoint proving what was removed,
    ///     while erasure leaves nothing identifying, including anchors that describe the data. An optional erasure
    ///     notice carries no hash.
    /// </remarks>
    Task<int> EraseAsync(
        AuditSegmentFilter filter,
        string reason,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Cuts, stores, and signs a checkpoint of a segment now; publication follows from the background retrier.
    /// </summary>
    /// <param name="segment">The segment to checkpoint.</param>
    /// <param name="cancellationToken">Cancels the cut before the checkpoint is stored.</param>
    /// <returns>The checkpoint that was cut, stored as pending.</returns>
    /// <exception cref="ArgumentException"><paramref name="segment" /> is null, empty, or whitespace.</exception>
    Task<AuditCheckpoint> CutCheckpointAsync(string segment, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Cuts, stores, and signs a labelled checkpoint of a segment now; publication follows from the background
    ///     retrier.
    /// </summary>
    /// <param name="segment">The segment to checkpoint.</param>
    /// <param name="label">
    ///     The label stored on the checkpoint and handed to signers and publishers, such as <c>manual</c> or
    ///     <c>daily</c>. It must not be empty or contain a line break.
    /// </param>
    /// <param name="cancellationToken">Cancels the cut before the checkpoint is stored.</param>
    /// <returns>The checkpoint that was cut, stored as pending.</returns>
    /// <exception cref="ArgumentException">
    ///     <paramref name="segment" /> or <paramref name="label" /> is null, empty, or whitespace.
    /// </exception>
    /// <remarks>
    ///     Signers and publishers switch on the label, so an application that cuts on its own rhythm, with
    ///     <c>CheckpointPolicies.Never()</c> and explicit cuts, labels its checkpoints the way a policy would, and an
    ///     anchor can tell an operator's manual cut from a scheduled one.
    /// </remarks>
    Task<AuditCheckpoint> CutCheckpointAsync(
        string segment,
        string label,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Publishes a final checkpoint for a segment, then deletes the segment's documents and closes it to new writes.
    /// </summary>
    /// <param name="segment">The segment to expire.</param>
    /// <param name="cancellationToken">Cancels expiry before the segment documents are deleted.</param>
    /// <returns>The final checkpoint.</returns>
    /// <exception cref="ArgumentException"><paramref name="segment" /> is null, empty, or whitespace.</exception>
    /// <remarks>
    ///     Retention-driven deletion uses this so the remaining segments still verify: each segment is an independent
    ///     chain, and the final checkpoint proves what the deleted segment held. Expiry is safe to retry: a second call on an
    ///     expired segment returns the stored final checkpoint instead of failing, and a call after an attempt that
    ///     stopped part-way reuses the final checkpoint that attempt stored.
    /// </remarks>
    Task<AuditCheckpoint> ExpireSegmentAsync(string segment, CancellationToken cancellationToken = default);
}
