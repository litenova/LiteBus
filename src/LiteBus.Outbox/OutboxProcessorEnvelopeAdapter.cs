using System;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;

namespace LiteBus.Outbox;

/// <summary>
///     Adapts a leased <see cref="OutboxEnvelope" /> to the orchestration processor envelope contract.
/// </summary>
internal sealed class OutboxProcessorEnvelopeAdapter : IProcessorEnvelope
{
    private readonly OutboxEnvelope _envelope;

    public OutboxProcessorEnvelopeAdapter(OutboxEnvelope envelope)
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
