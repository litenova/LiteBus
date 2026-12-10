using System;
using Marten.Schema;

namespace LiteBus.Projections.Storage.Marten;

/// <summary>
///     The Marten document that carries one processed projection event for <see cref="MartenProjectionTransactionRunner" />.
/// </summary>
/// <remarks>
///     <para>
///         The document identity is the escaped composite of the stable projection name and the unique event
///         identifier, so two deliveries of one event to one projection contend on one row. The runner inserts
///         the marker in the exact same session that commits the read-model writes, which is the Marten
///         equivalent of claiming the inbox deduplication row inside the read-model transaction.
///     </para>
///     <para>
///         Marten creates the storage for this document on first use under its default auto-create setting; the
///         application only names it explicitly when it wants to pin the schema, with
///         <c>options.Schema.For&lt;MartenProcessedProjectionEvent&gt;()</c> in its Marten configuration.
///     </para>
///     <para>
///         The properties are settable rather than init-only because Marten materializes documents through their
///         setters, the same documented exception the entity types of the relational adapters rely on. The marker
///         is insert-only and never updated, so it carries no optimistic concurrency version.
///     </para>
/// </remarks>
public sealed class MartenProcessedProjectionEvent
{
    /// <summary>
    ///     Gets or sets the escaped composite identity built from the projection name and the event identifier.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the stable projection name that processed the event.
    /// </summary>
    public string ProjectionName { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the unique event identifier that was processed.
    /// </summary>
    public string EventId { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the UTC timestamp when the event was marked as processed.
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
