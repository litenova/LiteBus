using System;
using Microsoft.Extensions.Logging;

namespace LiteBus.Commands.Idempotency;

/// <summary>
///     High-performance idempotency settlement log messages.
/// </summary>
internal static class IdempotencySettlementLogMessages
{
    private static readonly Action<ILogger, string, Exception> PostCommitCompleteFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2201, nameof(PostCommitCompleteFailed)),
            "Idempotency key {Key} could not be marked complete after the unit of work committed. The data is committed; the key stays claimed until the store's claim timeout, after which a repeat runs again.");

    private static readonly Action<ILogger, string, Exception> PostCommitReleaseFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2202, nameof(PostCommitReleaseFailed)),
            "Idempotency key {Key} could not be released after the unit of work commit failed. The commit exception is preserved; the key stays claimed until the store's claim timeout, after which a repeat runs again.");

    private static readonly Action<ILogger, string, Exception> RollbackReleaseFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2203, nameof(RollbackReleaseFailed)),
            "Idempotency key {Key} could not be released during the command batch rollback. The failure that stopped the batch is preserved; the key stays claimed until the store's claim timeout, after which a repeat runs again.");

    private static readonly Action<ILogger, string, Exception> AfterCommitReleaseFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2204, nameof(AfterCommitReleaseFailed)),
            "Idempotency key {Key} could not be released after the command batch committed. The data is committed; the key stays claimed until the store's claim timeout, after which a repeat runs again.");

    private static readonly Action<ILogger, string, Exception> SettlementReleaseFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2205, nameof(SettlementReleaseFailed)),
            "Idempotency key {Key} could not be released after its settlement failed. The settlement exception is preserved; the key stays claimed until the store's claim timeout, after which a repeat runs again.");

    private static readonly Action<ILogger, string, Exception> AfterUnitOfWorkCommitReleaseFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2206, nameof(AfterUnitOfWorkCommitReleaseFailed)),
            "Idempotency key {Key} could not be released after the unit of work committed. The data is committed; the key stays claimed until the store's claim timeout, after which a repeat runs again.");

    internal static void PostCommitCompleteFailed(ILogger logger, string key, Exception exception)
    {
        PostCommitCompleteFailedMessage(logger, key, exception);
    }

    internal static void PostCommitReleaseFailed(ILogger logger, string key, Exception exception)
    {
        PostCommitReleaseFailedMessage(logger, key, exception);
    }

    internal static void RollbackReleaseFailed(ILogger logger, string key, Exception exception)
    {
        RollbackReleaseFailedMessage(logger, key, exception);
    }

    internal static void AfterCommitReleaseFailed(ILogger logger, string key, Exception exception)
    {
        AfterCommitReleaseFailedMessage(logger, key, exception);
    }

    internal static void SettlementReleaseFailed(ILogger logger, string key, Exception exception)
    {
        SettlementReleaseFailedMessage(logger, key, exception);
    }

    internal static void AfterUnitOfWorkCommitReleaseFailed(ILogger logger, string key, Exception exception)
    {
        AfterUnitOfWorkCommitReleaseFailedMessage(logger, key, exception);
    }
}
