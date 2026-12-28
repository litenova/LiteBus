using System;
using Microsoft.Extensions.Logging;

namespace LiteBus.Commands.UnitOfWork;

/// <summary>
///     High-performance command unit-of-work log messages.
/// </summary>
internal static class CommandUnitOfWorkLogMessages
{
    private static readonly Action<ILogger, string, Exception> CommitListenerFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2301, nameof(CommitListenerFailed)),
            "Commit listener {ListenerType} threw after the command unit of work committed. The data is committed; the listener fault is logged and the mediation still succeeds.");

    private static readonly Action<ILogger, Exception?> RollbackFailedMessage =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(2302, nameof(RollbackFailed)),
            "The command unit of work rollback threw after the mediation ended without an exception to attach it to. The staged writes may not have been discarded.");

    private static readonly Action<ILogger, Exception?> CommitRollbackFailedMessage =
        LoggerMessage.Define(
            LogLevel.Warning,
            new EventId(2303, nameof(CommitRollbackFailed)),
            "The command unit of work rollback threw after the commit failed. The commit exception is preserved; the staged writes may not have been discarded.");

    internal static void CommitListenerFailed(ILogger logger, string listenerType, Exception exception)
    {
        CommitListenerFailedMessage(logger, listenerType, exception);
    }

    internal static void CommitRollbackFailed(ILogger logger, Exception exception)
    {
        CommitRollbackFailedMessage(logger, exception);
    }

    internal static void RollbackFailed(ILogger logger, Exception exception)
    {
        RollbackFailedMessage(logger, exception);
    }
}
