using System;
using LiteBus.Auditing.Abstractions;
using Microsoft.Extensions.Logging;

namespace LiteBus.Auditing;

/// <summary>
///     High-performance auditing chain log messages.
/// </summary>
internal static class AuditingLogMessages
{
    private static readonly Action<ILogger, string, Guid, Exception?> CheckpointCutRetriedMessage =
        LoggerMessage.Define<string, Guid>(
            LogLevel.Debug,
            new EventId(2701, nameof(CheckpointCutRetried)),
            "The audit segment '{Segment}' moved while checkpoint {CheckpointId} was cut; the stored checkpoint stays as a prefix anchor and the cut retries from the newer head.");

    private static readonly Action<ILogger, Guid, string, long, Exception?> CheckpointPublishFailedMessage =
        LoggerMessage.Define<Guid, string, long>(
            LogLevel.Warning,
            new EventId(2702, nameof(CheckpointPublishFailed)),
            "Publishing checkpoint {CheckpointId} of segment '{Segment}' at sequence {Sequence} failed; it stays pending and the next pass retries it.");

    private static readonly Action<ILogger, string, Exception?> DueCheckpointCutFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2703, nameof(DueCheckpointCutFailed)),
            "Cutting the due checkpoint of segment '{Segment}' failed; the next scan retries it.");

    private static readonly Action<ILogger, Exception?> CheckpointPublishPassFailedMessage =
        LoggerMessage.Define(
            LogLevel.Error,
            new EventId(2704, nameof(CheckpointPublishPassFailed)),
            "The checkpoint publish pass failed; the next pass runs after a backoff delay.");

    private static readonly Action<ILogger, Exception?> CheckpointPublishDisabledMessage =
        LoggerMessage.Define(
            LogLevel.Information,
            new EventId(2710, nameof(CheckpointPublishDisabled)),
            "The checkpoint publish and cut loop is disabled in this host; another host publishes pending checkpoints and cuts due ones.");

    private static readonly Action<ILogger, string, AuditOutcome, string, Exception?> AuditRecordWriteFailedMessage =
        LoggerMessage.Define<string, AuditOutcome, string>(
            LogLevel.Error,
            new EventId(2720, nameof(AuditRecordWriteFailed)),
            "The audit record for action '{Action}' with outcome {Outcome} in tenant '{TenantId}' could not be written; the record is missing from the audit trail.");

    private static readonly Action<ILogger, string, Exception?> AfterCommitLinkFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2705, nameof(AfterCommitLinkFailed)),
            "Linking the staged audit records of segment '{Segment}' after commit failed; the records stay staged and the link sweep retries them.");

    internal static void CheckpointCutRetried(ILogger logger, string segment, Guid checkpointId)
    {
        CheckpointCutRetriedMessage(logger, segment, checkpointId, null);
    }

    internal static void CheckpointPublishFailed(
        ILogger logger,
        Guid checkpointId,
        string segment,
        long sequence,
        Exception exception)
    {
        CheckpointPublishFailedMessage(logger, checkpointId, segment, sequence, exception);
    }

    internal static void DueCheckpointCutFailed(ILogger logger, string segment, Exception exception)
    {
        DueCheckpointCutFailedMessage(logger, segment, exception);
    }

    internal static void CheckpointPublishDisabled(ILogger logger)
    {
        CheckpointPublishDisabledMessage(logger, null);
    }

    internal static void CheckpointPublishPassFailed(ILogger logger, Exception exception)
    {
        CheckpointPublishPassFailedMessage(logger, exception);
    }

    internal static void AfterCommitLinkFailed(ILogger logger, string segment, Exception exception)
    {
        AfterCommitLinkFailedMessage(logger, segment, exception);
    }

    internal static void AuditRecordWriteFailed(
        ILogger logger,
        string action,
        AuditOutcome outcome,
        string? tenantId,
        Exception exception)
    {
        AuditRecordWriteFailedMessage(logger, action, outcome, tenantId ?? "(none)", exception);
    }
}
