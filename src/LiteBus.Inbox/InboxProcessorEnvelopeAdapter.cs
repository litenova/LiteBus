using System;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;

namespace LiteBus.Inbox;

/// <summary>
///     Adapts a leased <see cref="InboxEnvelope" /> to the orchestration processor envelope contract.
/// </summary>
internal sealed class InboxProcessorEnvelopeAdapter : IProcessorEnvelope
{
    private readonly InboxEnvelope _envelope;

    public InboxProcessorEnvelopeAdapter(InboxEnvelope envelope)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        _envelope = envelope;
    }

    /// <inheritdoc />
    public Guid MessageId => _envelope.Id;

    /// <inheritdoc />
    public string ContractName => _envelope.ContractName;

    /// <inheritdoc />
    public int ContractVersion => _envelope.ContractVersion;

    /// <inheritdoc />
    public string? CorrelationId => _envelope.CorrelationId;

    /// <inheritdoc />
    public string? CausationId => _envelope.CausationId;

    /// <inheritdoc />
    public string? TenantId => _envelope.TenantId;

    /// <inheritdoc />
    public string? Payload => _envelope.Payload;
}
