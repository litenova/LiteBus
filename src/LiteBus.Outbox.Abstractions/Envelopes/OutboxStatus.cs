namespace LiteBus.Outbox.Abstractions;

/// <summary>
///     Describes the lifecycle status of an outbox envelope during publication.
/// </summary>
public enum OutboxStatus
{
    /// <summary>
    ///     The envelope waits to be leased for publication.
    /// </summary>
    Pending = 0,

    /// <summary>
    ///     A publisher holds the lease and is publishing the envelope.
    /// </summary>
    Publishing = 1,

    /// <summary>
    ///     The envelope was published successfully.
    /// </summary>
    Published = 2,

    /// <summary>
    ///     Publication failed and the envelope may be retried.
    /// </summary>
    Failed = 3,

    /// <summary>
    ///     The envelope reached the retry limit or was moved aside by an operator.
    /// </summary>
    DeadLettered = 4
}
