using System;
using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Inbox.Abstractions;

/// <summary>
///     Maps stored inbox envelopes to acceptance receipts shared by writer implementations.
/// </summary>
internal static class InboxReceiptMapper
{
    internal static InboxReceipt<TMessage> CreateTypedReceipt<TMessage>(
        InboxEnvelope storedEnvelope,
        Type messageType,
        InboxAcceptOutcome outcome)
        where TMessage : notnull
    {
        return new InboxReceipt<TMessage>
        {
            Id = storedEnvelope.Id,
            MessageType = messageType,
            Contract = new MessageContractReference
            {
                Name = storedEnvelope.ContractName,
                Version = storedEnvelope.ContractVersion
            },
            AcceptedAt = storedEnvelope.CreatedAt,
            Trace = ResolveTrace(
                storedEnvelope.CorrelationId,
                storedEnvelope.CausationId,
                storedEnvelope.TraceContext),
            Tenant = ResolveTenant(storedEnvelope.TenantId),
            Outcome = outcome
        };
    }

    internal static InboxReceipt CreateUntypedReceipt(
        InboxEnvelope storedEnvelope,
        Type messageType,
        InboxAcceptOutcome outcome)
    {
        return new InboxReceipt
        {
            Id = storedEnvelope.Id,
            MessageType = messageType,
            Contract = new MessageContractReference
            {
                Name = storedEnvelope.ContractName,
                Version = storedEnvelope.ContractVersion
            },
            AcceptedAt = storedEnvelope.CreatedAt,
            Trace = ResolveTrace(
                storedEnvelope.CorrelationId,
                storedEnvelope.CausationId,
                storedEnvelope.TraceContext),
            Tenant = ResolveTenant(storedEnvelope.TenantId),
            Outcome = outcome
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
