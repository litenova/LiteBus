using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Saga.OutboxIntegration;

/// <summary>
///     Marks outbox envelopes that carry saga-scheduled wakeups.
/// </summary>
/// <remarks>
///     <para>
///         The scheduler stamps the schedule key into the envelope causation identifier and the idempotency key. The
///         causation identifier is visible on the processor envelope without a store read, so the dispatch hook
///         recognizes scheduled wakeups on the hot path. The idempotency key keeps the marker durable in the stored
///         row. A causation identifier names the cause of a message, and a scheduled wakeup exists because its
///         schedule caused it, so the marker does not repurpose the field.
///     </para>
/// </remarks>
internal static class SagaScheduleMarker
{
    /// <summary>
    ///     The causation identifier and idempotency key prefix shared by saga-scheduled wakeups.
    /// </summary>
    internal const string SchedulePrefix = "saga-schedule:";

    /// <summary>
    ///     Builds the idempotency key stored with a scheduled wakeup.
    /// </summary>
    /// <param name="key">The stable schedule key supplied by the caller.</param>
    /// <returns>The idempotency key persisted on the outbox row.</returns>
    internal static string IdempotencyKeyFor(string key)
    {
        return SchedulePrefix + key;
    }

    /// <summary>
    ///     Builds the causation identifier stored with a scheduled wakeup.
    /// </summary>
    /// <param name="key">The stable schedule key supplied by the caller.</param>
    /// <returns>The causation identifier persisted on the outbox row.</returns>
    internal static string CausationIdFor(string key)
    {
        return SchedulePrefix + key;
    }

    /// <summary>
    ///     Determines whether an envelope causation identifier marks a saga-scheduled wakeup.
    /// </summary>
    /// <param name="causationId">The envelope causation identifier.</param>
    /// <returns><see langword="true" /> when the envelope carries a scheduled wakeup; otherwise, <see langword="false" />.</returns>
    internal static bool IsScheduledWakeup(string? causationId)
    {
        return causationId is not null && causationId.StartsWith(SchedulePrefix, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Builds the trace metadata stored with a scheduled wakeup.
    /// </summary>
    /// <param name="key">The stable schedule key supplied by the caller.</param>
    /// <returns>The trace that binds the wakeup to its saga and names its schedule.</returns>
    /// <remarks>
    ///     <para>
    ///         The correlation identifier is read from ambient trace metadata so a wakeup scheduled inside the saga
    ///         mediation resolves the same saga row at delivery. Outside a traced mediation the schedule key stands
    ///         in, so the wakeup stays correlated with the schedule that caused it.
    ///     </para>
    /// </remarks>
    internal static MessageTrace ScheduleTrace(string key)
    {
        var ambient = MessageTrace.FromAmbient();

        var correlation = ambient switch
        {
            MessageTrace.Correlated correlated => correlated.CorrelationId,
            MessageTrace.Workflow workflow => workflow.CorrelationId,
            MessageTrace.Distributed distributed => distributed.CorrelationId,
            _ => null
        };

        return new MessageTrace.Workflow(correlation ?? key, CausationIdFor(key));
    }
}
