using System.Threading;

namespace LiteBus.Transport.Amqp;

/// <summary>
///     Tracks broker settlement for one AMQP delivery so a handler settle and the failure-path requeue cannot both
///     reach the broker.
/// </summary>
/// <remarks>
///     Settlement moves from pending to in progress when a broker acknowledgement or negative acknowledgement starts,
///     and to settled only after that broker call succeeds. A failed broker call returns the delivery to pending so
///     the caller or the failure path can settle it again. RabbitMQ closes the channel when a client acknowledges an
///     unknown delivery tag, so a delivery that is already settled or being settled is never sent to the broker twice.
/// </remarks>
internal sealed class AmqpDeliverySettlement
{
    /// <summary>
    ///     Indicates that the delivery has not been settled and no settle attempt is running.
    /// </summary>
    private const int Pending = 0;

    /// <summary>
    ///     Indicates that a broker settle call for the delivery is running.
    /// </summary>
    private const int InProgress = 1;

    /// <summary>
    ///     Indicates that the broker settle call for the delivery has succeeded.
    /// </summary>
    private const int Settled = 2;

    /// <summary>
    ///     Tracks the settlement state of the delivery.
    /// </summary>
    private int _state;

    /// <summary>
    ///     Gets a value indicating whether the broker has accepted settlement for the delivery.
    /// </summary>
    internal bool IsSettled => Volatile.Read(ref _state) == Settled;

    /// <summary>
    ///     Gets a value indicating whether a broker settle call for the delivery is running.
    /// </summary>
    internal bool IsSettlementInProgress => Volatile.Read(ref _state) == InProgress;

    /// <summary>
    ///     Begins settlement of the delivery when no settle is running and none has succeeded yet.
    /// </summary>
    /// <returns>
    ///     <see langword="true" /> when this call began settlement; <see langword="false" /> when the delivery was
    ///     already settled or another settle attempt is running.
    /// </returns>
    internal bool TryBeginSettlement()
    {
        return Interlocked.CompareExchange(ref _state, InProgress, Pending) == Pending;
    }

    /// <summary>
    ///     Marks the delivery as settled after the broker settle call succeeded.
    /// </summary>
    internal void CompleteSettlement()
    {
        Volatile.Write(ref _state, Settled);
    }

    /// <summary>
    ///     Returns the delivery to pending after the broker settle call failed.
    /// </summary>
    internal void RollbackSettlement()
    {
        Interlocked.CompareExchange(ref _state, Pending, InProgress);
    }
}
