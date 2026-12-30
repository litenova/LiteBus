using System;
using Marten.Schema;

namespace LiteBus.Projections.Storage.Marten;

/// <summary>
///     Marten document marking one event as processed by one projection, for deduplication.
/// </summary>
/// <remarks>
///     The document identity is the escaped composite of projection name and event identifier, so
///     two deliveries of one event to one projection contend on one row. The runner inserts the marker
///     in the same session that commits the read-model writes. The marker is insert-only and carries
///     no optimistic concurrency version. Properties are settable because Marten materializes documents
///     through setters. Marten creates storage on first use under its default auto-create setting.
/// </remarks>
public sealed class MartenProcessedProjectionEvent
{
    /// <summary>
    ///     Escaped composite identity built from the projection name and the event identifier.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    ///     Stable projection name that processed the event.
    /// </summary>
    public string ProjectionName { get; set; } = string.Empty;

    /// <summary>
    ///     Unique event identifier that was processed.
    /// </summary>
    public string EventId { get; set; } = string.Empty;

    /// <summary>
    ///     UTC timestamp when the event was marked as processed.
    /// </summary>
    public DateTimeOffset ProcessedAt { get; set; }

    /// <summary>
    ///     Builds the escaped composite document identity for one processed projection event.
    /// </summary>
    /// <param name="projectionName">The stable projection name used for deduplication.</param>
    /// <param name="eventId">The unique event identifier used for deduplication.</param>
    /// <returns>The document identity stored as <see cref="MartenProcessedProjectionEvent.Id" />.</returns>
    internal static string BuildId(string projectionName, string eventId)
    {
        return string.Concat(
            Uri.EscapeDataString(projectionName),
            "/",
            Uri.EscapeDataString(eventId));
    }
}
