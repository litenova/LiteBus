using System;
using Microsoft.Extensions.Logging;

namespace LiteBus.Outbox.DomainEvents;

/// <summary>
///     High-performance in-process publication log messages.
/// </summary>
internal static class DomainEventInProcessPublishLogMessages
{
    /// <summary>
    ///     The delegate that writes an in-process publication failure event.
    /// </summary>
    private static readonly Action<ILogger, string, Exception?> InProcessPublicationFailedMessage =
        LoggerMessage.Define<string>(
            LogLevel.Warning,
            new EventId(2014, nameof(InProcessPublicationFailed)),
            "In-process publication of domain event {EventType} failed. The remaining recorded events continue publishing.");

    /// <summary>
    ///     Logs that publishing one recorded domain event in process failed.
    /// </summary>
    /// <param name="logger">The logger receiving the event.</param>
    /// <param name="eventType">The full name of the domain event type that failed to publish.</param>
    /// <param name="exception">The exception that ended the publication.</param>
    public static void InProcessPublicationFailed(ILogger logger, string eventType, Exception exception)
    {
        InProcessPublicationFailedMessage(logger, eventType, exception);
    }
}
