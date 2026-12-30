using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Auditing.Abstractions;
using LiteBus.Messaging.Abstractions;
using Microsoft.Extensions.Logging;

namespace LiteBus.Auditing.Recording;

/// <summary>
///     Hands one audit record to the trail and applies the composition's policy when the write fails.
/// </summary>
/// <remarks>
///     <para>
///         A failed write is logged at error level with the record's action, outcome and tenant, and counted on
///         <see cref="LiteBusAuditingTelemetry.WriteFailuresInstrumentName" />. By default the mediation's own ending
///         stands: a denial still reaches the caller as a denial and a success still commits, without its record.
///     </para>
///     <para>
///         With <see cref="AuditingModuleBuilder.RequireRecord" />, a success whose record cannot be written fails the
///         mediation with <see cref="MessageFaultException" />, so the unit of work does not commit a change that has
///         no record. A record of any other outcome describes a mediation that already ended without a change, so
///         failing it would only replace the answer the caller receives; it is logged and counted either way.
///     </para>
/// </remarks>
internal sealed class AuditRecordWriteGuard
{
    internal const string RecordNotWrittenCode = "audit.record-not-written";

    private readonly ILogger? _logger;

    private readonly bool _requireRecord;

    public AuditRecordWriteGuard(ILogger<AuditRecordWriteGuard>? logger, bool requireRecord)
    {
        _logger = logger;
        _requireRecord = requireRecord;
    }

    internal async Task WriteAsync(
        AuditRecord record,
        Type messageType,
        Func<CancellationToken, Task> write,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentNullException.ThrowIfNull(write);

        try
        {
            await write(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // A trail can fail with any store or mapper exception; every one is logged, counted and either kept from replacing the mediation's ending or turned into a fault.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            if (_logger is not null)
            {
                AuditingLogMessages.AuditRecordWriteFailed(_logger, record.Action, record.Outcome, record.TenantId, exception);
            }

            AuditingMetrics.RecordWriteFailure(record);

            if (_requireRecord && record.Outcome == AuditOutcome.Succeeded)
            {
                throw new MessageFaultException(
                    messageType,
                    RecordNotWrittenCode,
                    $"The audit record for action '{record.Action}' could not be written, and the composition requires a record for every successful mediation.",
                    exception);
            }
        }
    }
}
