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
    private const int Pending = 0;

    private const int InProgress = 1;

    private const int Settled = 2;

    private int _state;

    internal bool IsSettled => Volatile.Read(ref _state) == Settled;

    internal bool IsSettlementInProgress => Volatile.Read(ref _state) == InProgress;

    internal bool TryBeginSettlement()
    {
        return Interlocked.CompareExchange(ref _state, InProgress, Pending) == Pending;
    }

    internal void CompleteSettlement()
    {
        Volatile.Write(ref _state, Settled);
    }

    internal void RollbackSettlement()
    {
        Interlocked.CompareExchange(ref _state, Pending, InProgress);
    }
}
