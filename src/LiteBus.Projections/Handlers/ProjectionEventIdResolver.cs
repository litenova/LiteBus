using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;

namespace LiteBus.Projections;

/// <summary>
///     Reads the durable event identifier a projection handler deduplicates on from the execution context.
/// </summary>
/// <remarks>
///     <para>
///         The identifier is the outbox envelope identifier when the event runs as an outbox dispatch, read from
///         the dispatch context the dispatcher stamps into the mediation items. It is the envelope identifier
///         rather than the mediation cause because several envelopes staged in one workflow share the trace the
///         cause carries, while every envelope has its own identifier.
///     </para>
///     <para>
///         Outside an outbox dispatch the resolver falls back to the mediation cause, which names the committed
///         fact that started the mediation. A mediation with neither carries no durable identifier, and projecting
///         it would deduplicate unrelated events against each other, so the resolver throws and the caller passes
///         an event identifier selector instead.
///     </para>
/// </remarks>
internal static class ProjectionEventIdResolver
{
    /// <summary>
    ///     Resolves the durable event identifier for the mediation running in <paramref name="executionContext" />.
    /// </summary>
    /// <param name="executionContext">The execution context of the mediation being handled.</param>
    /// <returns>The durable event identifier used for deduplication.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="executionContext" /> is <see langword="null" />.</exception>
    /// <exception cref="InvalidOperationException">
    ///     The execution context carries neither an outbox dispatch nor a mediation cause, so no durable event
    ///     identifier exists. Dispatch the event from the outbox, publish it with a mediation cause, or register the
    ///     projection with an event identifier selector.
    /// </exception>
    internal static string ResolveFromContext(IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(executionContext);

        if (OutboxDispatchContext.TryGet(executionContext.Items, out var dispatch))
        {
            return dispatch.EnvelopeId.ToString("D");
        }

        var causationId = executionContext.Cause?.CausationId;

        if (!string.IsNullOrWhiteSpace(causationId))
        {
            return causationId;
        }

        var correlationId = executionContext.Cause?.CorrelationId;

        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            return correlationId;
        }

        throw new InvalidOperationException(
            "The projection handler could not find a durable event identifier in the execution context. " +
            "Dispatch the event from the outbox so the envelope identifier is stamped into the mediation, " +
            "publish it with a mediation cause, or register the projection with an event identifier selector.");
    }
}
