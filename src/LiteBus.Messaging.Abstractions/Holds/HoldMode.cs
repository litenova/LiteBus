namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Specifies whether a pipeline hold allows concurrent readers or requires exclusive access.
/// </summary>
public enum HoldMode
{
    /// <summary>
    ///     Allows concurrent <see cref="Shared" /> holders on the same key while blocking <see cref="Exclusive" /> holders.
    /// </summary>
    Shared = 0,

    /// <summary>
    ///     Blocks both <see cref="Shared" /> and <see cref="Exclusive" /> holders on the same key until released.
    /// </summary>
    Exclusive = 1
}
