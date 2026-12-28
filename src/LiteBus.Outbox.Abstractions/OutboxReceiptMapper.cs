using System;
using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Maps stored outbox envelopes to enqueue receipts shared by writer implementations.
/// </summary>
internal static class OutboxReceiptMapper
{
    internal static OutboxReceipt CreateReceipt(
        OutboxEnvelope storedEnvelope,
        Type messageType,
        OutboxEnqueueOutcome outcome)
    {
        return new OutboxReceipt
        {
            Id = storedEnvelope.Id,
            MessageType = messageType,
            Contract = new MessageContractReference
            {
                Name = storedEnvelope.ContractName,
                Version = storedEnvelope.ContractVersion
            },
            StoredAt = storedEnvelope.CreatedAt,
            Trace = ResolveTrace(
                storedEnvelope.CorrelationId,
                storedEnvelope.CausationId,
                storedEnvelope.TraceContext),
            Tenant = ResolveTenant(storedEnvelope.TenantId),
            Outcome = outcome
        };
    }

    internal static OutboxReceipt<TEvent> CreateTypedReceipt<TEvent>(
        OutboxEnvelope storedEnvelope,
        Type messageType,
        OutboxEnqueueOutcome outcome)
        where TEvent : notnull
    {
        var receipt = CreateReceipt(storedEnvelope, messageType, outcome);

        return new OutboxReceipt<TEvent>
        {
            Id = receipt.Id,
            MessageType = receipt.MessageType,
            Contract = receipt.Contract,
            StoredAt = receipt.StoredAt,
            Trace = receipt.Trace,
            Tenant = receipt.Tenant,
            Outcome = receipt.Outcome
        };
    }

    private static MessageTrace ResolveTrace(
        string? correlationId,
        string? causationId,
        string? traceContext)
    {
        if (!string.IsNullOrWhiteSpace(traceContext) &&
            !string.IsNullOrWhiteSpace(correlationId) &&
            !string.IsNullOrWhiteSpace(causationId))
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

    private static TenantScope ResolveTenant(string? tenantId)
    {
        return string.IsNullOrWhiteSpace(tenantId)
            ? TenantScope.Unscoped.Instance
            : new TenantScope.Isolated(tenantId);
    }
}
