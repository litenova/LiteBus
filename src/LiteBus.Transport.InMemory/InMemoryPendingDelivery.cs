using System;
using System.Collections.Generic;

namespace LiteBus.Transport.InMemory;

/// <summary>
///     One pending in-memory delivery waiting for a consumer handler.
/// </summary>
internal sealed class InMemoryPendingDelivery
{
    public required ReadOnlyMemory<byte> Body { get; init; }

    public required IReadOnlyDictionary<string, object?> Headers { get; init; }

    public required string Destination { get; init; }

    public string? Route { get; init; }

    public string? MessageId { get; init; }

    public string? CorrelationId { get; init; }

    public bool Redelivered { get; init; }
}
