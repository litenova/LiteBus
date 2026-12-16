using LiteBus.Outbox.Abstractions;

namespace LiteBus.Testing;

/// <summary>
///     Pairs one deserialized outbox message payload with the stored envelope row it was read from.
/// </summary>
/// <typeparam name="TEvent">The concrete message type deserialized from the stored payload.</typeparam>
/// <param name="Message">The message instance deserialized from <see cref="OutboxEnvelope.Payload" />.</param>
/// <param name="Envelope">The stored row, carrying status, attempt count, last error, and contract fields.</param>
public sealed record OutboxTestEnvelope<TEvent>(TEvent Message, OutboxEnvelope Envelope)
    where TEvent : notnull;
