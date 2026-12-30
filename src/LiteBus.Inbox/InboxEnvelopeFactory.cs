using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Inbox;

/// <summary>
///     Creates inbox envelopes from acceptance items through contract lookup, serialization, and optional payload protection.
/// </summary>
public sealed class InboxEnvelopeFactory : IInboxEnvelopeFactory
{
    private readonly TimeProvider _clock;

    private readonly IContractReader _contractRegistry;

    private readonly IMessageContractResolver? _contractTypeResolver;

    private readonly IMessageSerializer _messageSerializer;

    private readonly IInboxPayloadProtector? _payloadProtector;

    private readonly bool _useAmbientTrace;

    private readonly bool _useAmbientTenant;

    /// <summary>
    ///     Creates an envelope factory from contract, serializer, clock, and optional protection settings.
    /// </summary>
    /// <param name="contractRegistry">Registry that maps message types to stable contracts.</param>
    /// <param name="messageSerializer">Serializer that creates the serialized payload.</param>
    /// <param name="clock">Clock that stamps acceptance time.</param>
    /// <param name="payloadProtector">Optional inbox protector applied before payloads are written to storage.</param>
    /// <param name="contractTypeResolver">
    ///     Resolver that overrides contract lookup type selection. When omitted, the declared message type is used:
    ///     the item <c>MessageType</c> when supplied, otherwise the runtime message type.
    /// </param>
    /// <param name="envelopeOptions">
    ///     Envelope options. When <see cref="InboxEnvelopeOptions.UseAmbientTrace" /> is set, untraced
    ///     accepts inherit the ambient trace. When <see cref="InboxEnvelopeOptions.UseAmbientTenant" /> is set, unscoped
    ///     accepts inherit the ambient tenant. When omitted, accepts keep the trace and tenant their item carries.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="contractRegistry" />, <paramref name="messageSerializer" />, or <paramref name="clock" />
    ///     is <see langword="null" />.
    /// </exception>
    public InboxEnvelopeFactory(
        IContractReader contractRegistry,
        IMessageSerializer messageSerializer,
        TimeProvider clock,
        IInboxPayloadProtector? payloadProtector = null,
        IMessageContractResolver? contractTypeResolver = null,
        InboxEnvelopeOptions? envelopeOptions = null)
    {
        _contractRegistry = contractRegistry ?? throw new ArgumentNullException(nameof(contractRegistry));
        _messageSerializer = messageSerializer ?? throw new ArgumentNullException(nameof(messageSerializer));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _payloadProtector = payloadProtector;
        _contractTypeResolver = contractTypeResolver;
        _useAmbientTrace = envelopeOptions?.UseAmbientTrace ?? false;
        _useAmbientTenant = envelopeOptions?.UseAmbientTenant ?? false;
    }

    /// <inheritdoc />
    public Task<InboxEnvelope> CreateAsync(
        InboxAcceptItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        var messageType = item.MessageType ?? item.Message.GetType();
        return CreateCoreAsync(item.Message, messageType, item.Metadata, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InboxEnvelope>> CreateBatchAsync(
        IReadOnlyList<InboxAcceptItem> items,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items.Count == 0)
        {
            return [];
        }

        var tasks = new Task<InboxEnvelope>[items.Count];

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];

            tasks[index] = CreateCoreAsync(
                item.Message,
                item.MessageType ?? item.Message.GetType(),
                item.Metadata,
                cancellationToken);
        }

        return await Task.WhenAll(tasks).ConfigureAwait(false);
    }

    private async Task<InboxEnvelope> CreateCoreAsync(
        object message,
        Type messageType,
        InboxAcceptMetadata metadata,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentNullException.ThrowIfNull(metadata);

        if (!messageType.IsInstanceOfType(message))
        {
            throw new ArgumentException(
                $"The supplied message instance is not assignable to '{messageType.FullName}'.",
                nameof(message));
        }

        InboxCommandMessageGuard.EnsureVoidCommand(messageType);

        var contract = _contractRegistry.GetContract(ResolveContractType(messageType, message));
        var acceptedAt = _clock.GetUtcNow();
        var id = DurableEnvelopeMetadataMapper.ResolveMessageId(metadata.Identity);
        var tenantId = DurableEnvelopeMetadataMapper.ResolveTenantId(ResolveTenant(metadata.Tenant));
        var payload = await _messageSerializer.SerializeAsync(message, cancellationToken).ConfigureAwait(false);
        payload = await PayloadProtection.ProtectAsync(
                payload,
                _payloadProtector,
                new PayloadProtectionContext
                {
                    MessageId = id,
                    ContractName = contract.Name,
                    ContractVersion = contract.Version,
                    TenantId = tenantId,
                    Axis = "inbox"
                },
                cancellationToken)
            .ConfigureAwait(false);
        var (correlationId, causationId, traceContext) = DurableEnvelopeMetadataMapper.ResolveTraceColumns(ResolveTrace(metadata.Trace));

        return new InboxEnvelope
        {
            Id = id,
            ContractName = contract.Name,
            ContractVersion = contract.Version,
            Payload = payload,
            CreatedAt = acceptedAt,
            VisibleAfter = DurableEnvelopeMetadataMapper.ResolveVisibleAfter(metadata.Visibility, _clock),
            AttemptCount = 0,
            Status = InboxStatus.Pending,
            IdempotencyKey = DurableEnvelopeMetadataMapper.ResolveIdempotencyKey(metadata.Idempotency),
            IdempotencyConflictMode = DurableEnvelopeMetadataMapper.ResolveIdempotencyConflictMode(metadata.Idempotency),
            CorrelationId = correlationId,
            CausationId = causationId,
            TenantId = tenantId,
            TraceContext = traceContext
        };
    }

    private MessageTrace ResolveTrace(MessageTrace trace)
    {
        if (!_useAmbientTrace || trace is not MessageTrace.None)
        {
            return trace;
        }

        return MessageTrace.FromAmbient();
    }

    private TenantScope ResolveTenant(TenantScope tenant)
    {
        if (!_useAmbientTenant || tenant is not TenantScope.Unscoped)
        {
            return tenant;
        }

        var ambientTenantId = AmbientExecutionContext.GetCurrentOrDefault()?.Identity.TenantId;

        return string.IsNullOrWhiteSpace(ambientTenantId)
            ? TenantScope.Unscoped.Instance
            : new TenantScope.Isolated(ambientTenantId);
    }

    private Type ResolveContractType(Type declaredType, object message)
    {
        return _contractTypeResolver?.ResolveContractType(declaredType, message) ?? declaredType;
    }
}
