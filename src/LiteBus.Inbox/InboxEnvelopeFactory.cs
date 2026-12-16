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
///     Default implementation of <see cref="IInboxEnvelopeFactory" />.
/// </summary>
public sealed class InboxEnvelopeFactory : IInboxEnvelopeFactory
{
    /// <summary>
    ///     Gets the time provider used to stamp acceptance time and resolve relative visibility.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     Gets the registry used to map the runtime message type to a stable contract.
    /// </summary>
    private readonly IContractReader _contractRegistry;

    /// <summary>
    ///     Gets the optional resolver that selects the CLR type used for contract lookup.
    /// </summary>
    private readonly IMessageContractResolver? _contractTypeResolver;

    /// <summary>
    ///     Gets the serializer used to create the serialized payload.
    /// </summary>
    private readonly IMessageSerializer _messageSerializer;

    /// <summary>
    ///     Gets the optional inbox protector applied before payloads are written to storage.
    /// </summary>
    private readonly IInboxPayloadProtector? _payloadProtector;

    /// <summary>
    ///     Gets a value indicating whether untraced accepts inherit the ambient trace.
    /// </summary>
    private readonly bool _useAmbientTrace;

    /// <summary>
    ///     Gets a value indicating whether unscoped accepts inherit the ambient tenant.
    /// </summary>
    private readonly bool _useAmbientTenant;

    /// <summary>
    ///     Initializes a new instance of the <see cref="InboxEnvelopeFactory" /> class.
    /// </summary>
    /// <param name="contractRegistry">The registry used to map message types to stable contracts.</param>
    /// <param name="messageSerializer">The serializer used to create the serialized payload.</param>
    /// <param name="clock">The time provider used to stamp acceptance time.</param>
    /// <param name="payloadProtector">The optional inbox protector applied before payloads are written to storage.</param>
    /// <param name="contractTypeResolver">
    ///     The optional resolver that overrides contract lookup type selection. When omitted, the declared message type
    ///     is used, which is the item <c>MessageType</c> when supplied and otherwise the runtime message type.
    /// </param>
    /// <param name="envelopeOptions">
    ///     The optional envelope options. When <see cref="InboxEnvelopeOptions.UseAmbientTrace" /> is set, untraced
    ///     accepts inherit the ambient trace. When <see cref="InboxEnvelopeOptions.UseAmbientTenant" /> is set, unscoped
    ///     accepts inherit the ambient tenant. When omitted, accepts keep the trace and tenant their item carries.
    /// </param>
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

    /// <summary>
    ///     Creates one inbox envelope from a message instance and acceptance metadata.
    /// </summary>
    /// <param name="message">The message instance to serialize.</param>
    /// <param name="messageType">The runtime message type used for contract lookup.</param>
    /// <param name="metadata">The acceptance metadata applied outside the payload.</param>
    /// <param name="cancellationToken">A token used to cancel serialization.</param>
    /// <returns>The inbox envelope ready for store persistence or staging.</returns>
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

    /// <summary>
    ///     Resolves the trace metadata persisted with an envelope, propagating ambient state when opted in.
    /// </summary>
    /// <param name="trace">The trace metadata supplied by the caller.</param>
    /// <returns>
    ///     The caller trace when the opt-in is off or the trace is explicit; otherwise, the ambient trace, or
    ///     <see cref="MessageTrace.None" /> outside a mediation.
    /// </returns>
    private MessageTrace ResolveTrace(MessageTrace trace)
    {
        if (!_useAmbientTrace || trace is not MessageTrace.None)
        {
            return trace;
        }

        return MessageTrace.FromAmbient();
    }

    /// <summary>
    ///     Resolves the tenant metadata persisted with an envelope, propagating ambient state when opted in.
    /// </summary>
    /// <param name="tenant">The tenant metadata supplied by the caller.</param>
    /// <returns>
    ///     The caller tenant when the opt-in is off or the tenant is explicit; otherwise, the ambient tenant, or
    ///     <see cref="TenantScope.Unscoped" /> outside a mediation or when the ambient identity carries no tenant.
    /// </returns>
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

    /// <summary>
    ///     Resolves the CLR type passed to <see cref="IContractReader.GetContract" /> for one acceptance call.
    /// </summary>
    /// <param name="declaredType">The declared message type supplied by the caller.</param>
    /// <param name="message">The message instance being accepted.</param>
    /// <returns>The CLR type used for contract lookup.</returns>
    private Type ResolveContractType(Type declaredType, object message)
    {
        return _contractTypeResolver?.ResolveContractType(declaredType, message) ?? declaredType;
    }
}
