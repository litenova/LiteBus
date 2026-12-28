namespace LiteBus.Transport.InMemory;

/// <summary>
///     Configures the process-local in-memory transport.
/// </summary>
public sealed record InMemoryTransportOptions
{
    /// <summary>
    ///     The default number of unsettled deliveries admitted per destination.
    /// </summary>
    public const int DefaultDestinationCapacity = 1024;

    /// <summary>
    ///     Maximum number of queued and in-flight deliveries admitted for each destination.
    /// </summary>
    /// <value>
    ///     Default is <c>1024</c> deliveries (<see cref="DefaultDestinationCapacity" />). Values less than 1 are rejected
    ///     at broker and module construction.
    /// </value>
    /// <remarks>
    ///     Publishers wait asynchronously when a destination reaches this limit. A delivery releases its capacity
    ///     only after it is accepted or discarded; requeue retains the existing capacity reservation.
    /// </remarks>
    public int DestinationCapacity { get; init; } = DefaultDestinationCapacity;
}
