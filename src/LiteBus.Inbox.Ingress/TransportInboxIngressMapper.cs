using System;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Abstractions.Exceptions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Transport.Abstractions;

namespace LiteBus.Inbox.Ingress;

/// <summary>
///     Maps transport deliveries to inbox acceptance metadata.
/// </summary>
internal static class TransportInboxIngressMapper
{
    /// <summary>
    ///     Builds inbox acceptance metadata from LiteBus transport headers and message properties.
    /// </summary>
    /// <param name="message">The received transport delivery.</param>
    /// <param name="mappingOptions">The ingress mapping policy applied to identity and idempotency headers.</param>
    /// <returns>The metadata passed to <see cref="IInbox.AcceptAsync(InboxAcceptItem, System.Threading.CancellationToken)" />.</returns>
    public static InboxAcceptMetadata ToInboxAcceptMetadata(
        TransportMessage message,
        TransportInboxIngressMappingOptions mappingOptions)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(mappingOptions);

        return new InboxAcceptMetadata
        {
            Identity = ResolveIdentity(message, mappingOptions),
            Idempotency = ResolveIdempotency(message, mappingOptions),
            Visibility = ResolveVisibility(message, mappingOptions),
            Trace = ResolveTrace(message),
            Tenant = ResolveTenant(message, mappingOptions)
        };
    }

    /// <summary>
    ///     Reads a required string header from the delivery.
    /// </summary>
    /// <param name="message">The received transport delivery.</param>
    /// <param name="headerName">The header name to read.</param>
    /// <returns>The header value.</returns>
    /// <exception cref="TransportHeaderMappingException">The header is missing or empty.</exception>
    public static string GetRequiredHeader(TransportMessage message, string headerName)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(headerName);

        var value = TransportHeaderValues.GetString(message.Headers, headerName);

        if (string.IsNullOrWhiteSpace(value))
        {
            throw TransportHeaderMappingException.MissingRequiredHeader(headerName);
        }

        return value;
    }

    /// <summary>
    ///     Reads the contract version header and parses it as a positive integer.
    /// </summary>
    /// <param name="message">The received transport delivery.</param>
    /// <returns>The contract version.</returns>
    /// <exception cref="TransportHeaderMappingException">The header is missing or not a positive integer.</exception>
    public static int GetRequiredContractVersion(TransportMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        var rawValue = GetRequiredHeader(message, TransportHeaders.ContractVersion);

        if (!int.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var version) || version <= 0)
        {
            throw TransportHeaderMappingException.InvalidRequiredHeader(
                TransportHeaders.ContractVersion,
                "the value must be a positive integer.");
        }

        return version;
    }

    private static MessageIdentity ResolveIdentity(
        TransportMessage message,
        TransportInboxIngressMappingOptions mappingOptions)
    {
        if (mappingOptions.TrustApplicationHeaders)
        {
            var headerMessageId = TryGetMessageId(message);

            if (headerMessageId is { } suppliedId)
            {
                return new MessageIdentity.Supplied(suppliedId);
            }
        }

        var brokerDeliveryId = TryGetBrokerDeliveryId(message, mappingOptions);

        if (string.IsNullOrWhiteSpace(brokerDeliveryId))
        {
            if (mappingOptions.RequireStableIdentity)
            {
                throw new InboxIngressException(
                    "Ingress requires a stable broker delivery id. Supply a transport message id or disable RequireStableIdentity.");
            }

            return MessageIdentity.Generated.Instance;
        }

        return new MessageIdentity.Supplied(CreateIdentityFromBrokerDeliveryId(message, brokerDeliveryId));
    }

    private static Idempotency ResolveIdempotency(
        TransportMessage message,
        TransportInboxIngressMappingOptions mappingOptions)
    {
        if (mappingOptions.TrustApplicationHeaders)
        {
            var key = TransportHeaderValues.GetString(message.Headers, TransportHeaders.IdempotencyKey);

            if (!string.IsNullOrWhiteSpace(key))
            {
                return new Idempotency.Keyed(key);
            }
        }

        var brokerDeliveryId = TryGetBrokerDeliveryId(message, mappingOptions);

        if (string.IsNullOrWhiteSpace(brokerDeliveryId))
        {
            if (mappingOptions.RequireStableIdentity)
            {
                throw new InboxIngressException(
                    "Ingress requires a stable broker delivery id for idempotency. Supply a transport message id or disable RequireStableIdentity.");
            }

            return Idempotency.None.Instance;
        }

        return new Idempotency.Keyed(CreateBrokerScopedIdempotencyKey(message, brokerDeliveryId));
    }

    private static MessageVisibility ResolveVisibility(
        TransportMessage message,
        TransportInboxIngressMappingOptions mappingOptions)
    {
        if (!mappingOptions.TrustApplicationHeaders)
        {
            return MessageVisibility.Immediate.Instance;
        }

        var delay = TryGetVisibleAfterDelay(message);

        if (delay is { } relativeDelay)
        {
            return new MessageVisibility.After(relativeDelay);
        }

        var visibleAfter = TryGetVisibleAfter(message);

        return visibleAfter is { } at
            ? new MessageVisibility.At(at)
            : MessageVisibility.Immediate.Instance;
    }

    /// <summary>
    ///     Resolves trace metadata from correlation, causation, and trace-context headers.
    /// </summary>
    /// <param name="message">The received transport delivery.</param>
    /// <returns>The trace specification represented by the ingress headers.</returns>
    /// <remarks>
    ///     Correlation headers are always honored, even when application headers are distrusted. Trust mode only
    ///     governs identity, idempotency, tenant, and visibility headers.
    /// </remarks>
    private static MessageTrace ResolveTrace(TransportMessage message)
    {
        var correlationId = TransportHeaderValues.GetString(message.Headers, TransportHeaders.CorrelationId) ?? message.CorrelationId;
        var causationId = TransportHeaderValues.GetString(message.Headers, TransportHeaders.CausationId);
        var traceContext = TransportHeaderValues.GetString(message.Headers, TransportHeaders.TraceContext);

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

    private static TenantScope ResolveTenant(
        TransportMessage message,
        TransportInboxIngressMappingOptions mappingOptions)
    {
        if (!mappingOptions.TrustApplicationHeaders)
        {
            return TenantScope.Unscoped.Instance;
        }

        var tenantId = TransportHeaderValues.GetString(message.Headers, TransportHeaders.TenantId);

        return !string.IsNullOrWhiteSpace(tenantId)
            ? new TenantScope.Isolated(tenantId)
            : TenantScope.Unscoped.Instance;
    }

    private static Guid? TryGetMessageId(TransportMessage message)
    {
        var rawValue = TransportHeaderValues.GetString(message.Headers, TransportHeaders.MessageId) ?? message.MessageId;

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        return Guid.TryParse(rawValue, out var messageId) ? messageId : null;
    }

    private static string? TryGetBrokerDeliveryId(TransportMessage message, TransportInboxIngressMappingOptions mappingOptions)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(mappingOptions);

        string? rawValue = mappingOptions.TrustApplicationHeaders
            ? TransportHeaderValues.GetString(message.Headers, TransportHeaders.MessageId) ?? message.MessageId
            : message.MessageId;

        return string.IsNullOrWhiteSpace(rawValue) ? null : rawValue;
    }

    /// <summary>
    ///     Creates a stable inbox message id from a broker delivery identifier.
    /// </summary>
    /// <param name="message">The received transport delivery.</param>
    /// <param name="brokerDeliveryId">The broker-scoped delivery identifier.</param>
    /// <returns>A supplied identity GUID derived from the broker delivery id.</returns>
    /// <remarks>
    ///     The deterministic input includes the normalized ingress destination, matching the broker-scoped
    ///     idempotency key, so the same delivery id on two ingress sources maps to two inbox rows when inbox tables
    ///     are shared. A broker delivery id that already parses as a <see cref="Guid" /> is used verbatim because
    ///     GUID delivery ids are globally unique; the same GUID on two destinations names the same logical delivery.
    /// </remarks>
    private static Guid CreateIdentityFromBrokerDeliveryId(TransportMessage message, string brokerDeliveryId)
    {
        if (Guid.TryParse(brokerDeliveryId, out var messageId))
        {
            return messageId;
        }

        var destination = string.IsNullOrWhiteSpace(message.Destination) ? "unknown" : message.Destination;
        return CreateDeterministicGuid($"ingress-identity:{destination}:{brokerDeliveryId}");
    }

    private static string CreateBrokerScopedIdempotencyKey(TransportMessage message, string brokerDeliveryId)
    {
        var destination = string.IsNullOrWhiteSpace(message.Destination) ? "unknown" : message.Destination;
        return $"ingress:{destination}:{brokerDeliveryId}";
    }

    private static Guid CreateDeterministicGuid(string value)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(value));
        Span<byte> guidBytes = stackalloc byte[16];
        hash.AsSpan(0, 16).CopyTo(guidBytes);
        guidBytes[6] = (byte) ((guidBytes[6] & 0x0F) | 0x50);
        guidBytes[8] = (byte) ((guidBytes[8] & 0x3F) | 0x80);
        return new Guid(guidBytes);
    }

    private static DateTimeOffset? TryGetVisibleAfter(TransportMessage message)
    {
        var rawValue = TransportHeaderValues.GetString(message.Headers, TransportHeaders.VisibleAfter);

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        return DateTimeOffset.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var visibleAfter)
            ? visibleAfter
            : null;
    }

    private static TimeSpan? TryGetVisibleAfterDelay(TransportMessage message)
    {
        var rawValue = TransportHeaderValues.GetString(message.Headers, TransportHeaders.VisibleAfterDelay);

        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        if (TimeSpan.TryParse(rawValue, CultureInfo.InvariantCulture, out var delay) && delay >= TimeSpan.Zero)
        {
            return delay;
        }

        if (long.TryParse(rawValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks) && ticks >= 0)
        {
            return TimeSpan.FromTicks(ticks);
        }

        return null;
    }
}
