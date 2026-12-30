using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.ImmediateDispatch;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Outbox;

/// <summary>
///     Creates outbox envelopes from enqueue items, applying contract lookup, serialization, payload protection,
///     and immediate-dispatch marking.
/// </summary>
public sealed class OutboxEnvelopeFactory : IOutboxEnvelopeFactory
{
    private const string BroadcastHandlerLabel = "(all)";

    private readonly TimeProvider _clock;

    private readonly IContractReader _contractRegistry;

    private readonly IMessageContractResolver? _contractTypeResolver;

    private readonly OutboxEnqueueOptions? _enqueueOptions;

    private readonly OutboxImmediateDispatchOptions? _immediateDispatchOptions;

    private readonly object _immediateGate = new();

    private readonly HashSet<Guid> _immediateEnvelopeIds = [];

    private readonly ILogger<OutboxEnvelopeFactory> _logger;

    private readonly IMessageReader? _messageReader;

    private readonly IMessageSerializer _messageSerializer;

    private readonly IOutboxPayloadProtector? _payloadProtector;

    private readonly IServiceProvider? _serviceProvider;

    /// <summary>
    ///     Creates an <see cref="OutboxEnvelopeFactory" /> from the supplied contract registry, serializer, and
    ///     <paramref name="clock" />, with the supplied optional protections, resolvers, options, services, and
    ///     logger.
    /// </summary>
    /// <param name="contractRegistry">Registry used to map event types to stable contracts.</param>
    /// <param name="messageSerializer">Serializer used to create the serialized payload.</param>
    /// <param name="clock">Time provider used to stamp storage time.</param>
    /// <param name="payloadProtector">The optional outbox protector applied before payloads are written to storage.</param>
    /// <param name="contractTypeResolver">
    ///     The optional resolver that overrides contract lookup type selection. When omitted, the runtime event type is
    ///     used.
    /// </param>
    /// <param name="messageReader">
    ///     The optional registry used to resolve subscribed main handlers for per-handler delivery. Required when
    ///     <see cref="OutboxEnqueueOptions.PerHandlerDelivery" /> is enabled; composition supplies the shared registry.
    /// </param>
    /// <param name="enqueueOptions">The optional enqueue options. When omitted, ambient trace and per-handler delivery stay off.</param>
    /// <param name="immediateDispatchOptions">
    ///     The optional immediate dispatch options. When omitted, no envelope is marked for immediate dispatch.
    /// </param>
    /// <param name="serviceProvider">
    ///     The optional service provider used to resolve the scoped immediate dispatch tracker. When omitted, staged
    ///     envelopes are not reported for dispatch after the commit.
    /// </param>
    /// <param name="logger">The logger used for scheduled immediate dispatch skip diagnostics, or <see langword="null" /> to discard it.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="contractRegistry" />, <paramref name="messageSerializer" />, or
    ///     <paramref name="clock" /> is <see langword="null" />.
    /// </exception>
    public OutboxEnvelopeFactory(
        IContractReader contractRegistry,
        IMessageSerializer messageSerializer,
        TimeProvider clock,
        IOutboxPayloadProtector? payloadProtector = null,
        IMessageContractResolver? contractTypeResolver = null,
        IMessageReader? messageReader = null,
        OutboxEnqueueOptions? enqueueOptions = null,
        OutboxImmediateDispatchOptions? immediateDispatchOptions = null,
        IServiceProvider? serviceProvider = null,
        ILogger<OutboxEnvelopeFactory>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(contractRegistry);

        _contractRegistry = contractRegistry;
        ArgumentNullException.ThrowIfNull(messageSerializer);

        _messageSerializer = messageSerializer;
        ArgumentNullException.ThrowIfNull(clock);

        _clock = clock;
        _payloadProtector = payloadProtector;
        _contractTypeResolver = contractTypeResolver;
        _messageReader = messageReader;
        _enqueueOptions = enqueueOptions;
        _immediateDispatchOptions = immediateDispatchOptions;
        _serviceProvider = serviceProvider;
        _logger = logger ?? NullLogger<OutboxEnvelopeFactory>.Instance;
    }

    /// <summary>
    ///     Records a staged envelope in the scoped immediate dispatch tracker when this instance marked it for
    ///     immediate dispatch during creation.
    /// </summary>
    /// <param name="envelopeId">The staged envelope identifier.</param>
    /// <remarks>
    ///     Shipped transactional outbox paths call this after they stage an envelope that was newly enqueued, so the
    ///     commit listener dispatches exactly the immediate envelopes the mediation staged. Identifiers that this
    ///     instance did not mark are ignored, so callers pass every staged envelope without deciding immediacy
    ///     themselves. Duplicate submissions report the existing row instead of staging, so callers pass only
    ///     <see cref="OutboxEnqueueOutcome.Enqueued" /> results. Reporting consumes the mark, so every marked
    ///     identifier leaves the set exactly once and the set never grows with the number of enqueues.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void RecordStagedImmediateEnvelope(Guid envelopeId)
    {
        lock (_immediateGate)
        {
            if (!_immediateEnvelopeIds.Remove(envelopeId))
            {
                return;
            }
        }

        if (_serviceProvider is null)
        {
            return;
        }

        if (_serviceProvider.GetService(typeof(StagedImmediateEnvelopes)) is StagedImmediateEnvelopes staged)
        {
            staged.Add(envelopeId);
        }
    }

    /// <summary>
    ///     Discards the immediate dispatch mark recorded for one envelope identifier.
    /// </summary>
    /// <param name="envelopeId">The envelope identifier whose mark is discarded.</param>
    /// <remarks>
    ///     The plain outbox writer calls this after it appends an envelope directly, because no commit listener
    ///     stages that envelope for dispatch after a commit. Discarding removes the identifier from the mark set, so
    ///     envelopes persisted without commit staging never accumulate in this instance. Identifiers that this
    ///     instance did not mark are ignored.
    /// </remarks>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public void DiscardImmediateEnvelopeMark(Guid envelopeId)
    {
        lock (_immediateGate)
        {
            _immediateEnvelopeIds.Remove(envelopeId);
        }
    }

    /// <inheritdoc />
    public Task<OutboxEnvelope> CreateAsync<TEvent>(
        OutboxEnqueueItem<TEvent> item,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        ArgumentNullException.ThrowIfNull(item);

        return CreateCoreAsync(item.Message, item.Message.GetType(), item.Metadata, item.Message.GetType(), null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<OutboxEnvelope> CreateAsync(
        OutboxEnqueueItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        return CreateCoreAsync(item.Message, item.MessageType, item.Metadata, item.MessageType, null, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxEnvelope>> CreateManyAsync<TEvent>(
        OutboxEnqueueItem<TEvent> item,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        ArgumentNullException.ThrowIfNull(item);

        return CreateManyCoreAsync(item.Message, item.Message.GetType(), item.Metadata, cancellationToken);
    }

    /// <inheritdoc />
    public Task<IReadOnlyList<OutboxEnvelope>> CreateManyAsync(
        OutboxEnqueueItem item,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);

        return CreateManyCoreAsync(item.Message, item.MessageType, item.Metadata, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxEnvelope>> CreateBatchAsync<TEvent>(
        IReadOnlyList<OutboxEnqueueItem<TEvent>> items,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items.Count == 0)
        {
            return [];
        }

        var tasks = new Task<IReadOnlyList<OutboxEnvelope>>[items.Count];

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];

            tasks[index] = CreateManyCoreAsync(
                item.Message,
                item.Message.GetType(),
                item.Metadata,
                cancellationToken);
        }

        var perItemEnvelopes = await Task.WhenAll(tasks).ConfigureAwait(false);
        List<OutboxEnvelope> envelopes = [];

        for (var index = 0; index < perItemEnvelopes.Length; index++)
        {
            envelopes.AddRange(perItemEnvelopes[index]);
        }

        return envelopes;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<OutboxEnvelope>> CreateBatchAsync(
        IReadOnlyList<OutboxEnqueueItem> items,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items.Count == 0)
        {
            return [];
        }

        var tasks = new Task<IReadOnlyList<OutboxEnvelope>>[items.Count];

        for (var index = 0; index < items.Count; index++)
        {
            var item = items[index];

            tasks[index] = CreateManyCoreAsync(
                item.Message,
                item.MessageType,
                item.Metadata,
                cancellationToken);
        }

        var perItemEnvelopes = await Task.WhenAll(tasks).ConfigureAwait(false);
        List<OutboxEnvelope> envelopes = [];

        for (var index = 0; index < perItemEnvelopes.Length; index++)
        {
            envelopes.AddRange(perItemEnvelopes[index]);
        }

        return envelopes;
    }

    private async Task<OutboxEnvelope> CreateCoreAsync(
        object eventInstance,
        Type eventType,
        OutboxEnqueueMetadata metadata,
        Type immediateCandidate,
        string? handler,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eventInstance);
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(immediateCandidate);

        if (!eventType.IsInstanceOfType(eventInstance))
        {
            throw new ArgumentException(
                $"The supplied event instance is not assignable to '{eventType.FullName}'.",
                nameof(eventInstance));
        }

        var contract = _contractRegistry.GetContract(ResolveContractType(eventType, eventInstance));
        var storedAt = _clock.GetUtcNow();
        var id = DurableEnvelopeMetadataMapper.ResolveMessageId(metadata.Identity);
        var tenantId = ResolveTenantId(metadata.Tenant);
        var payload = await _messageSerializer.SerializeAsync(eventInstance, cancellationToken).ConfigureAwait(false);
        payload = await PayloadProtection.ProtectAsync(
                payload,
                _payloadProtector,
                new PayloadProtectionContext
                {
                    MessageId = id,
                    ContractName = contract.Name,
                    ContractVersion = contract.Version,
                    TenantId = tenantId,
                    Axis = "outbox"
                },
                cancellationToken)
            .ConfigureAwait(false);
        var trace = ResolveTrace(metadata.Trace);
        var (correlationId, causationId, traceContext) = DurableEnvelopeMetadataMapper.ResolveTraceColumns(trace);
        ThrowIfInvalidTraceContext(traceContext, metadata);

        var envelope = new OutboxEnvelope
        {
            Id = id,
            ContractName = contract.Name,
            ContractVersion = contract.Version,
            Payload = payload,
            Topic = ResolveTopic(metadata.Target),
            CreatedAt = storedAt,
            VisibleAfter = DurableEnvelopeMetadataMapper.ResolveVisibleAfter(metadata.Visibility, _clock),
            Status = OutboxStatus.Pending,
            AttemptCount = 0,
            CorrelationId = correlationId,
            CausationId = causationId,
            TenantId = tenantId,
            IdempotencyKey = DurableEnvelopeMetadataMapper.ResolveIdempotencyKey(metadata.Idempotency),
            IdempotencyConflictMode = DurableEnvelopeMetadataMapper.ResolveIdempotencyConflictMode(metadata.Idempotency),
            TraceContext = traceContext
        };

        return MarkImmediateWhenEligible(envelope, immediateCandidate, metadata, handler);
    }

    private async Task<IReadOnlyList<OutboxEnvelope>> CreateManyCoreAsync(
        object eventInstance,
        Type eventType,
        OutboxEnqueueMetadata metadata,
        CancellationToken cancellationToken)
    {
        if (_enqueueOptions?.PerHandlerDelivery != true)
        {
            return [await CreateCoreAsync(eventInstance, eventType, metadata, eventType, null, cancellationToken).ConfigureAwait(false)];
        }

        if (_messageReader is null)
        {
            throw new InvalidOperationException(
                "Per-handler delivery requires an IMessageReader. Compose through AddOutboxModule with " +
                "EnablePerHandlerDelivery, which supplies the shared registry, or pass the registry to the " +
                "OutboxEnvelopeFactory constructor.");
        }

        var handlers = ResolveHandlerIdentities(_messageReader, eventType);
        var envelopes = new OutboxEnvelope[handlers.Count];

        for (var index = 0; index < handlers.Count; index++)
        {
            var (subscriberName, handlerType) = handlers[index];
            var envelope = await CreateCoreAsync(
                    eventInstance,
                    eventType,
                    DerivePerHandlerMetadata(metadata, subscriberName),
                    handlerType,
                    subscriberName,
                    cancellationToken)
                .ConfigureAwait(false);

            envelopes[index] = envelope with { Handler = subscriberName };
        }

        return envelopes;
    }

    /// <summary>
    ///     Resolves the distinct subscriber names of the main handlers subscribed to an event, in ordinal order.
    /// </summary>
    /// <param name="messageReader">The registry used to resolve the event descriptor.</param>
    /// <param name="eventType">The runtime event type.</param>
    /// <returns>The subscribed handler identities with the handler type behind each name.</returns>
    /// <exception cref="NoHandlerFoundException">No main handler subscribes to the event.</exception>
    /// <remarks>
    ///     Direct and indirect main handlers both count: a handler registered for a base event type still runs when the
    ///     event is published, so it still needs its own envelope. Names come from the handler descriptors, so a
    ///     projection adapter is recorded under its projection's subscriber name rather than the adapter's full type
    ///     name. Descriptors are deduplicated by subscriber name because one handler class may implement several
    ///     contracts for the same event.
    /// </remarks>
    private static IReadOnlyList<(string SubscriberName, Type HandlerType)> ResolveHandlerIdentities(
        IMessageReader messageReader,
        Type eventType)
    {
        var identities = new SortedDictionary<string, Type>(StringComparer.Ordinal);
        var descriptor = messageReader.Find(eventType);

        if (descriptor is not null)
        {
            foreach (var handler in descriptor.Handlers)
            {
                identities.TryAdd(SubscriberNames.Resolve(handler), handler.HandlerType);
            }

            foreach (var handler in descriptor.IndirectHandlers)
            {
                identities.TryAdd(SubscriberNames.Resolve(handler), handler.HandlerType);
            }
        }

        if (identities.Count == 0)
        {
            throw new NoHandlerFoundException(eventType);
        }

        return [.. identities.Select(static entry => (entry.Key, entry.Value))];
    }

    /// <summary>
    ///     Marks an envelope for immediate dispatch when its candidate carries the dispatch attribute and the item
    ///     requests immediate visibility.
    /// </summary>
    /// <param name="envelope">The envelope created for the current enqueue attempt.</param>
    /// <param name="immediateCandidate">The type checked for <see cref="DispatchImmediatelyAttribute" />.</param>
    /// <param name="metadata">The enqueue metadata applied outside the payload.</param>
    /// <param name="handler">The subscriber name the envelope is addressed to, or <see langword="null" /> for a broadcast envelope.</param>
    /// <returns>The envelope with the fallback visibility when eligible; otherwise the envelope unchanged.</returns>
    /// <remarks>
    ///     With per-handler delivery the candidate is the target handler type; otherwise it is the event type.
    ///     Scheduled visibility is never immediate. A marked envelope stays invisible to the background processor for
    ///     the fallback delay, using the same clock source as other visibility writes, so the processor delivers it
    ///     when the process stops before dispatching. An immediate-addressed envelope staged with scheduled visibility
    ///     is reported through a Debug log and the skipped scheduled counter instead of being marked.
    /// </remarks>
    private OutboxEnvelope MarkImmediateWhenEligible(
        OutboxEnvelope envelope,
        Type immediateCandidate,
        OutboxEnqueueMetadata metadata,
        string? handler)
    {
        if (_immediateDispatchOptions is null)
        {
            return envelope;
        }

        if (immediateCandidate.GetCustomAttribute<DispatchImmediatelyAttribute>(inherit: false) is null)
        {
            return envelope;
        }

        if (metadata.Visibility is not MessageVisibility.Immediate)
        {
            ReportScheduledImmediateSkip(envelope, handler);
            return envelope;
        }

        var marked = envelope with
        {
            VisibleAfter = _clock.GetUtcNow().Add(_immediateDispatchOptions.FallbackDelay)
        };

        lock (_immediateGate)
        {
            _immediateEnvelopeIds.Add(marked.Id);
        }

        return marked;
    }

    private void ReportScheduledImmediateSkip(OutboxEnvelope envelope, string? handler)
    {
        OutboxImmediateDispatchLogMessages.ImmediateDispatchScheduledSkipped(
            _logger,
            envelope.Id,
            envelope.ContractName,
            handler ?? BroadcastHandlerLabel);
        OutboxImmediateDispatchTelemetry.RecordScheduledSkipped(envelope.ContractName);
    }

    /// <summary>
    ///     Derives per-handler identity and idempotency metadata so each fanned-out envelope stays unique.
    /// </summary>
    /// <param name="metadata">The enqueue metadata supplied by the caller.</param>
    /// <param name="handler">The subscriber name the envelope is addressed to.</param>
    /// <returns>Metadata with identity and idempotency derived for one handler.</returns>
    /// <remarks>
    ///     <para>
    ///         A caller-supplied message identifier is derived deterministically from the supplied value and the handler,
    ///         so a retried enqueue resolves to the same per-handler rows instead of inserting duplicates. Generated
    ///         identity needs no derivation because every envelope creation allocates a fresh identifier.
    ///     </para>
    ///     <para>
    ///         A keyed idempotency key is suffixed with the handler, following the same <c>{key}:{suffix}</c> shape as
    ///         <see cref="Idempotency.FromCommandKey" />, so per-handler envelopes deduplicate per handler rather than
    ///         collapsing onto one row. The conflict mode is preserved.
    ///     </para>
    /// </remarks>
    private static OutboxEnqueueMetadata DerivePerHandlerMetadata(OutboxEnqueueMetadata metadata, string handler)
    {
        MessageIdentity identity = metadata.Identity switch
        {
            MessageIdentity.Supplied supplied => new MessageIdentity.Supplied(DerivePerHandlerId(supplied.Value, handler)),
            _ => MessageIdentity.Generated.Instance
        };

        Idempotency idempotency = metadata.Idempotency switch
        {
            Idempotency.Keyed keyed => new Idempotency.Keyed($"{keyed.Key}:{handler}", keyed.ConflictMode),
            _ => Idempotency.None.Instance
        };

        return metadata with
        {
            Identity = identity,
            Idempotency = idempotency
        };
    }

    private static Guid DerivePerHandlerId(Guid messageId, string handler)
    {
        var input = Encoding.UTF8.GetBytes($"{messageId:N}:{handler}");
        var hash = SHA256.HashData(input);

        return new Guid(new ReadOnlySpan<byte>(hash, 0, 16));
    }

    private MessageTrace ResolveTrace(MessageTrace trace)
    {
        if (trace is MessageTrace.None && _enqueueOptions?.UseAmbientTrace == true)
        {
            return MessageTrace.FromAmbient();
        }

        return trace;
    }

    private string? ResolveTenantId(TenantScope tenant)
    {
        if (tenant is TenantScope.Unscoped && _enqueueOptions?.UseAmbientTenant == true)
        {
            var ambientTenantId = AmbientExecutionContext.GetCurrentOrDefault()?.Identity.TenantId;

            return string.IsNullOrWhiteSpace(ambientTenantId) ? null : ambientTenantId;
        }

        return DurableEnvelopeMetadataMapper.ResolveTenantId(tenant);
    }

    private static string? ResolveTopic(PublicationTarget target)
    {
        return target switch
        {
            PublicationTarget.Topic topic when !string.IsNullOrWhiteSpace(topic.Name) => topic.Name,
            PublicationTarget.Exchange exchange when !string.IsNullOrWhiteSpace(exchange.Name) => exchange.Name,
            PublicationTarget.Queue queue when !string.IsNullOrWhiteSpace(queue.Name) => queue.Name,
            _ => null
        };
    }

    private Type ResolveContractType(Type declaredType, object eventInstance)
    {
        return _contractTypeResolver?.ResolveContractType(declaredType, eventInstance) ?? eventInstance.GetType();
    }

    /// <summary>
    ///     Validates that a distributed trace context is valid JSON text before it reaches storage.
    /// </summary>
    /// <param name="traceContext">The trace context column value resolved from enqueue metadata.</param>
    /// <param name="metadata">The enqueue metadata that supplied the trace context.</param>
    /// <exception cref="ArgumentException">The trace context is not valid JSON text.</exception>
    /// <remarks>
    ///     PostgreSQL stores the value as jsonb and rejects non-JSON at insert, while other providers would persist it
    ///     and fail on read. Validating here fails fast on every provider with one clear error.
    /// </remarks>
    private static void ThrowIfInvalidTraceContext(string? traceContext, OutboxEnqueueMetadata metadata)
    {
        if (string.IsNullOrWhiteSpace(traceContext))
        {
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(traceContext);
        }
        catch (JsonException exception)
        {
            throw new ArgumentException(
                "The distributed trace context must be valid JSON text because the outbox stores it as JSON. " +
                "Pass a JSON object such as {\"traceparent\":\"00-...\"} instead of a raw traceparent string.",
                nameof(metadata),
                exception);
        }
    }
}
