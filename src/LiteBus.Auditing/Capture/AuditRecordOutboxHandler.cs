using System;
using LiteBus.Auditing.Abstractions;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;

namespace LiteBus.Auditing.Capture;

/// <summary>
///     Writes outbox-delivered audit records to the audit store.
/// </summary>
/// <remarks>
///     <para>
///         Under <see cref="AuditCapture.AfterCommitThroughOutbox" />, the transactional outbox delivers each
///         enqueued record after the business transaction commits, at least once. The audit store holds one document
///         per record id, so a redelivered record overwrites rather than duplicates.
///     </para>
///     <para>
///         Delivery runs as its own mediation: it carries no business change, so the record is written straight to
///         the store rather than captured again. Enqueuing it again would deliver it again without end. The handler
///         therefore writes through <see cref="IDeliveredAuditRecordWriter" />, which the auditing module registers
///         over the backend audit store trail, never through the capturing entry trail registered as
///         <see cref="IAuditTrail" />.
///     </para>
/// </remarks>
public sealed class AuditRecordOutboxHandler : IEventHandler<AuditRecordOutboxMessage>
{
    private readonly IDeliveredAuditRecordWriter _writer;

    /// <summary>
    ///     Creates a handler that writes delivered records through <paramref name="writer" /> without capturing
    ///     them again.
    /// </summary>
    /// <param name="writer">Writes delivered records straight to the audit store, without capturing them again.</param>
    /// <exception cref="ArgumentNullException"><paramref name="writer" /> is <see langword="null" />.</exception>
    public AuditRecordOutboxHandler(IDeliveredAuditRecordWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        _writer = writer;
    }

    /// <inheritdoc />
    public async Task HandleAsync(AuditRecordOutboxMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        AuditRecord record = message.Record;

        await _writer.WriteDeliveredAsync(record, cancellationToken).ConfigureAwait(false);
    }
}
