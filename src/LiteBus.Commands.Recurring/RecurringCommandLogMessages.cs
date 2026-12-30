using System;
using Microsoft.Extensions.Logging;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     High-performance recurring command loop log messages.
/// </summary>
internal static class RecurringCommandLogMessages
{
    private static readonly Action<ILogger, string, TimeSpan, Exception?> LoopStartedMessage =
        LoggerMessage.Define<string, TimeSpan>(
            LogLevel.Information,
            new EventId(2101, nameof(LoopStarted)),
            "Recurring command loop for {CommandType} started with interval {Interval}.");

    private static readonly Action<ILogger, string, Exception?> LoopDisabledMessage =
        LoggerMessage.Define<string>(
            LogLevel.Information,
            new EventId(2102, nameof(LoopDisabled)),
            "Recurring command loop for {CommandType} is disabled and will not run.");

    private static readonly Action<ILogger, string, Exception> PassFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(2103, nameof(PassFailed)),
            "Recurring command {CommandType} failed. The loop continues after the configured error backoff.");

    private static readonly Action<ILogger, string, string, Exception?> PassConflictedMessage =
        LoggerMessage.Define<string, string>(
            LogLevel.Information,
            new EventId(2104, nameof(PassConflicted)),
            "Recurring command {CommandType} lost a concurrency race ({ConflictType}); another instance changed the same data. The loop continues at its normal interval.");

    private static readonly Action<ILogger, string, string, Exception?> LeaseSkippedMessage =
        LoggerMessage.Define<string, string>(
            LogLevel.Debug,
            new EventId(2105, nameof(LeaseSkipped)),
            "Recurring command {CommandType} skipped a pass because the '{LeaseName}' lease is held by another instance. The loop continues at its normal interval.");

    private static readonly Action<ILogger, string, string, Exception?> LeaseLostMessage =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId(2106, nameof(LeaseLost)),
            "Recurring command {CommandType} lost the '{LeaseName}' lease mid-pass: renewal stopped, so another instance may take over. The busy period ends and the loop backs off.");

    private static readonly Action<ILogger, string, int, string, string, Exception?> BatchRefusedMessage =
        LoggerMessage.Define<string, int, string, string>(
            LogLevel.Warning,
            new EventId(2107, nameof(BatchRefused)),
            "Recurring batch source {SourceType} rolled back: the command at index {FailedIndex} ({CommandType}) was refused ({RefusalCode}). The loop continues after the configured error backoff.");

    private static readonly Action<ILogger, string, int, string, string, Exception?> BatchItemRefusedMessage =
        LoggerMessage.Define<string, int, string, string>(
            LogLevel.Warning,
            new EventId(2113, nameof(BatchItemRefused)),
            "Recurring batch source {SourceType}: the command at index {FailedIndex} ({CommandType}) was refused ({RefusalCode}). The batch continues with the next item.");

    private static readonly Action<ILogger, string, int, string, Exception> BatchItemFailedMessage =
        LoggerMessage.Define<string, int, string>(
            LogLevel.Error,
            new EventId(2108, nameof(BatchItemFailed)),
            "Recurring batch source {SourceType}: the command at index {FailedIndex} ({CommandType}) failed. The batch continues with the next item.");

    private static readonly Action<ILogger, string, int, int, Exception?> BatchCompletedWithFailuresMessage =
        LoggerMessage.Define<string, int, int>(
            LogLevel.Warning,
            new EventId(2109, nameof(BatchCompletedWithFailures)),
            "Recurring batch source {SourceType} finished with {FailedCount} of {TotalCount} items failed. The loop continues after the configured error backoff.");

    private static readonly Action<ILogger, string, string, Exception> TenantCommandFailedMessage =
        LoggerMessage.Define<string, string>(
            LogLevel.Error,
            new EventId(2110, nameof(TenantCommandFailed)),
            "Recurring tenant sweep {CommandType} failed for tenant {TenantId}. The sweep continues with the next tenant.");

    private static readonly Action<ILogger, string, string, string, Exception?> TenantCommandRefusedMessage =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Warning,
            new EventId(2111, nameof(TenantCommandRefused)),
            "Recurring tenant sweep {CommandType} command for tenant {TenantId} was refused ({RefusalCode}). The sweep continues with the next tenant.");

    private static readonly Action<ILogger, string, int, int, Exception?> SweepCompletedWithFailuresMessage =
        LoggerMessage.Define<string, int, int>(
            LogLevel.Warning,
            new EventId(2112, nameof(SweepCompletedWithFailures)),
            "Recurring tenant sweep {CommandType} finished with {FailedCount} of {TotalCount} tenants failed. The loop continues after the configured error backoff.");

    private static readonly Action<ILogger, string, int, Exception?> MissedOccurrencesMessage =
        LoggerMessage.Define<string, int>(
            LogLevel.Warning,
            new EventId(2114, nameof(MissedOccurrences)),
            "Recurring command {CommandType} missed {MissedCount} occurrence(s) while down or busy.");

    private static readonly Action<ILogger, string, int, Exception?> TruncatedMissedOccurrencesMessage =
        LoggerMessage.Define<string, int>(
            LogLevel.Warning,
            new EventId(2115, nameof(TruncatedMissedOccurrences)),
            "Recurring command {CommandType} missed more than {MissedCount} counted occurrence(s) while down or busy; the loop skips to the next occurrence after now.");

    private static readonly Action<ILogger, string, DateTimeOffset, Exception?> CatchUpPassFiredMessage =
        LoggerMessage.Define<string, DateTimeOffset>(
            LogLevel.Information,
            new EventId(2116, nameof(CatchUpPassFired)),
            "Recurring command {CommandType} runs one catch-up pass for the missed occurrence at {Occurrence}.");

    private static readonly Action<ILogger, string, int, int, Exception?> SweepMissedOccurrencesMessage =
        LoggerMessage.Define<string, int, int>(
            LogLevel.Warning,
            new EventId(2117, nameof(SweepMissedOccurrences)),
            "Recurring tenant sweep {CommandType} missed {MissedCount} occurrence(s) across {TenantCount} tenant(s) while down or busy.");

    private static readonly Action<ILogger, string, int, Exception?> SweepCatchUpPassesFiredMessage =
        LoggerMessage.Define<string, int>(
            LogLevel.Information,
            new EventId(2118, nameof(SweepCatchUpPassesFired)),
            "Recurring tenant sweep {CommandType} runs catch-up passes for {TenantCount} tenant(s) with a missed occurrence inside the catch-up window.");

    private static readonly Action<ILogger, string, string, string, Exception?> TenantLeaseSkippedMessage =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Debug,
            new EventId(2119, nameof(TenantLeaseSkipped)),
            "Recurring tenant sweep {CommandType} skipped tenant {TenantId} because the '{LeaseName}' lease is held by another instance. The sweep continues with the next tenant.");

    private static readonly Action<ILogger, string, int, int, Exception?> SweepTenantsNotDueMessage =
        LoggerMessage.Define<string, int, int>(
            LogLevel.Debug,
            new EventId(2120, nameof(SweepTenantsNotDue)),
            "Recurring tenant sweep {CommandType} skipped {SkippedCount} of {TotalCount} tenant(s) with no due occurrence.");

    private static readonly Action<ILogger, string, Exception?> OccurrenceStoreFallbackMessage =
        LoggerMessage.Define<string>(
            LogLevel.Debug,
            new EventId(2122, nameof(OccurrenceStoreFallback)),
            "Recurring command {CommandType} has no IRecurringOccurrenceStore registered; occurrences are tracked in process memory only and a miss across a restart is best-effort.");

    private static readonly Action<ILogger, string, Exception> RegistrationFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Error,
            new EventId(2123, nameof(RegistrationFailed)),
            "Recurring registration {RegistrationType} failed during a deterministic run. The remaining registrations still ran; the failure is rethrown to the caller after the pass.");

    internal static void LoopStarted(ILogger logger, string commandType, TimeSpan interval)
    {
        LoopStartedMessage(logger, commandType, interval, null);
    }

    internal static void LoopDisabled(ILogger logger, string commandType)
    {
        LoopDisabledMessage(logger, commandType, null);
    }

    internal static void PassFailed(ILogger logger, string commandType, Exception exception)
    {
        PassFailedMessage(logger, commandType, exception);
    }

    internal static void PassConflicted(ILogger logger, string commandType, string conflictType)
    {
        PassConflictedMessage(logger, commandType, conflictType, null);
    }

    internal static void LeaseSkipped(ILogger logger, string commandType, string leaseName)
    {
        LeaseSkippedMessage(logger, commandType, leaseName, null);
    }

    internal static void LeaseLost(ILogger logger, string commandType, string leaseName)
    {
        LeaseLostMessage(logger, commandType, leaseName, null);
    }

    internal static void BatchRefused(ILogger logger, string sourceType, int failedIndex, string commandType, string refusalCode)
    {
        BatchRefusedMessage(logger, sourceType, failedIndex, commandType, refusalCode, null);
    }

    internal static void BatchItemRefused(ILogger logger, string sourceType, int failedIndex, string commandType, string refusalCode)
    {
        BatchItemRefusedMessage(logger, sourceType, failedIndex, commandType, refusalCode, null);
    }

    internal static void BatchItemFailed(ILogger logger, string sourceType, int failedIndex, string commandType, Exception exception)
    {
        BatchItemFailedMessage(logger, sourceType, failedIndex, commandType, exception);
    }

    internal static void BatchCompletedWithFailures(ILogger logger, string sourceType, int failedCount, int totalCount)
    {
        BatchCompletedWithFailuresMessage(logger, sourceType, failedCount, totalCount, null);
    }

    internal static void TenantCommandFailed(ILogger logger, string commandType, string tenantId, Exception exception)
    {
        TenantCommandFailedMessage(logger, commandType, tenantId, exception);
    }

    internal static void TenantCommandRefused(ILogger logger, string commandType, string tenantId, string refusalCode)
    {
        TenantCommandRefusedMessage(logger, commandType, tenantId, refusalCode, null);
    }

    internal static void SweepCompletedWithFailures(ILogger logger, string commandType, int failedCount, int totalCount)
    {
        SweepCompletedWithFailuresMessage(logger, commandType, failedCount, totalCount, null);
    }

    internal static void MissedOccurrences(ILogger logger, string commandType, int missedCount)
    {
        MissedOccurrencesMessage(logger, commandType, missedCount, null);
    }

    internal static void TruncatedMissedOccurrences(ILogger logger, string commandType, int missedCount)
    {
        TruncatedMissedOccurrencesMessage(logger, commandType, missedCount, null);
    }

    internal static void CatchUpPassFired(ILogger logger, string commandType, DateTimeOffset occurrence)
    {
        CatchUpPassFiredMessage(logger, commandType, occurrence, null);
    }

    /// <summary>
    ///     Writes a sweep missed-occurrences event.
    /// </summary>
    /// <param name="logger">The logger receiving the event.</param>
    /// <param name="commandType">The command type the sweep sends.</param>
    /// <param name="missedCount">The number of occurrences that passed without running, counted per tenant.</param>
    /// <param name="tenantCount">The number of tenants with a missed occurrence.</param>
    /// <remarks>
    ///     Counts are capped per tenant where evaluation stopped early; see
    ///     <see cref="RecurringOccurrencePlanner" />.
    /// </remarks>
    internal static void SweepMissedOccurrences(ILogger logger, string commandType, int missedCount, int tenantCount)
    {
        SweepMissedOccurrencesMessage(logger, commandType, missedCount, tenantCount, null);
    }

    internal static void SweepCatchUpPassesFired(ILogger logger, string commandType, int tenantCount)
    {
        SweepCatchUpPassesFiredMessage(logger, commandType, tenantCount, null);
    }

    internal static void TenantLeaseSkipped(ILogger logger, string commandType, string tenantId, string leaseName)
    {
        TenantLeaseSkippedMessage(logger, commandType, tenantId, leaseName, null);
    }

    internal static void SweepTenantsNotDue(ILogger logger, string commandType, int skippedCount, int totalCount)
    {
        SweepTenantsNotDueMessage(logger, commandType, skippedCount, totalCount, null);
    }

    internal static void OccurrenceStoreFallback(ILogger logger, string commandType)
    {
        OccurrenceStoreFallbackMessage(logger, commandType, null);
    }

    internal static void RegistrationFailed(ILogger logger, string registrationType, Exception exception)
    {
        RegistrationFailedMessage(logger, registrationType, exception);
    }
}
