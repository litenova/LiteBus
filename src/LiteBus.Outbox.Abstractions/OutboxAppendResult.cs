namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Carries the stored envelope and whether the append inserted it.
/// </summary>
/// <param name="Envelope">The stored envelope, or the existing envelope the append resolved to.</param>
/// <param name="Outcome">Whether the append inserted the envelope or resolved an existing envelope.</param>
public sealed record OutboxAppendResult(OutboxEnvelope Envelope, OutboxEnqueueOutcome Outcome);
