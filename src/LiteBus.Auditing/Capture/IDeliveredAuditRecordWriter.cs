using System.Threading;
using LiteBus.Auditing.Abstractions;
using System.Threading.Tasks;

namespace LiteBus.Auditing.Capture;

/// <summary>
///     Writes an audit record delivered through the transactional outbox straight to the audit store.
/// </summary>
/// <remarks>
///     <para>
///         A delivered record was already captured once, in the business transaction that enqueued it. Writing it
///         again through the capturing entry trail would capture it a second time and, under
///         <see cref="AuditCapture.AfterCommitThroughOutbox" />, enqueue it again without end. This writer bypasses
///         capture and writes to the backend audit store trail directly.
///     </para>
///     <para>
///         The auditing module registers the capture coordinator as this writer, so the delivered record lands on
///         the same backend trail captured records are written to.
///     </para>
/// </remarks>
public interface IDeliveredAuditRecordWriter
{
    /// <summary>
    ///     Writes one delivered audit record to the audit store, without capturing it again.
    /// </summary>
    /// <param name="record">The audit record delivered through the transactional outbox.</param>
    /// <param name="cancellationToken">The token used to cancel the write.</param>
    /// <returns>A task representing the asynchronous write.</returns>
    ValueTask WriteDeliveredAsync(AuditRecord record, CancellationToken cancellationToken = default);
}
