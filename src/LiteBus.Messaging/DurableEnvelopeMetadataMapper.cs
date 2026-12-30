using System;
using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Messaging;

/// <summary>
///     Projects durable metadata value objects onto envelope column values shared by inbox and outbox writers.
/// </summary>
internal static class DurableEnvelopeMetadataMapper
{
    internal static Guid ResolveMessageId(MessageIdentity identity)
    {
        return identity switch
        {
            MessageIdentity.Supplied supplied => supplied.Value,
            _ => Guid.NewGuid()
        };
    }

    internal static DateTimeOffset? ResolveVisibleAfter(MessageVisibility visibility, TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);

        return visibility switch
        {
            MessageVisibility.At at => at.VisibleAfter,
            MessageVisibility.After after =>
                clock.GetUtcNow().Add(after.Delay),
            _ => null
        };
    }

    internal static string? ResolveIdempotencyKey(Abstractions.DurableMessaging.Idempotency idempotency)
    {
        return idempotency switch
        {
            Abstractions.DurableMessaging.Idempotency.Keyed keyed when !string.IsNullOrWhiteSpace(keyed.Key) => keyed.Key,
            _ => null
        };
    }

    internal static IdempotencyConflictMode ResolveIdempotencyConflictMode(Abstractions.DurableMessaging.Idempotency idempotency)
    {
        return idempotency switch
        {
            Abstractions.DurableMessaging.Idempotency.Keyed keyed => keyed.ConflictMode,
            _ => IdempotencyConflictMode.ReturnExisting
        };
    }

    internal static (string? CorrelationId, string? CausationId, string? TraceContext) ResolveTraceColumns(
        MessageTrace trace)
    {
        return trace switch
        {
            MessageTrace.Correlated correlated => (correlated.CorrelationId, null, null),
            MessageTrace.Workflow workflow => (workflow.CorrelationId, workflow.CausationId, null),
            MessageTrace.Distributed distributed => (
                distributed.CorrelationId,
                distributed.CausationId,
                distributed.TraceContext),
            _ => (null, null, null)
        };
    }

    internal static string? ResolveTenantId(TenantScope tenant)
    {
        return tenant switch
        {
            TenantScope.Isolated isolated when !string.IsNullOrWhiteSpace(isolated.TenantId) => isolated.TenantId,
            _ => null
        };
    }

    internal static MessageTrace ResolveTrace(
        string? correlationId,
        string? causationId,
        string? traceContext)
    {
        if (!string.IsNullOrWhiteSpace(traceContext) && !string.IsNullOrWhiteSpace(correlationId) && !string.IsNullOrWhiteSpace(causationId))
        {
            return new MessageTrace.Distributed(correlationId, causationId, traceContext);
        }

        if (!string.IsNullOrWhiteSpace(correlationId) && !string.IsNullOrWhiteSpace(causationId))
        {
            return new MessageTrace.Workflow(correlationId, causationId);
        }

        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            return new MessageTrace.Correlated(correlationId);
        }

        return MessageTrace.None.Instance;
    }

    internal static TenantScope ResolveTenant(string? tenantId)
    {
        return string.IsNullOrWhiteSpace(tenantId)
            ? TenantScope.Unscoped.Instance
            : new TenantScope.Isolated(tenantId);
    }
}
