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
///         Outside an outbox dispatch the resolver falls back to the causation identifier of the mediation cause,
///         which names the committed fact that started the mediation. The correlation identifier never serves,
///         because every envelope staged in one workflow shares it, so unrelated events would deduplicate
///         against each other. A mediation with neither the dispatch context nor a causation identifier carries
///         no durable identifier, so the resolver throws and the caller passes an event identifier selector
///         instead.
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

        throw new InvalidOperationException(
            "The projection handler could not find a durable event identifier in the execution context. " +
            "Dispatch the event from the outbox so the envelope identifier is stamped into the mediation, " +
            "publish it with a mediation cause, or register the projection with an event identifier selector.");
    }
}
