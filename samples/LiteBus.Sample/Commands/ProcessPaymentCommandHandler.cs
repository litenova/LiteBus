using LiteBus.Commands.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Sample.CommandBatches;
using LiteBus.Sample.Events;

namespace LiteBus.Sample.Commands;

/// <summary>
///     Stages the sample ledger update and its durable event in the sample unit of work, so both apply at the
///     commit for in-process publication.
/// </summary>
public sealed class ProcessPaymentCommandHandler : ICommandHandler<ProcessPaymentCommand>
{
    /// <summary>
    ///     The sample payment state store.
    /// </summary>
    private readonly PaymentLedger _ledger;

    /// <summary>
    ///     The scoped unit of work that commits the staged payment and envelope.
    /// </summary>
    private readonly SampleUnitOfWork _unitOfWork;

    /// <summary>
    ///     The transactional durable event writer.
    /// </summary>
    private readonly ITransactionalOutbox _outbox;

    /// <summary>
    ///     Initializes a new instance of the <see cref="ProcessPaymentCommandHandler" /> class.
    /// </summary>
    /// <param name="ledger">The sample payment state store.</param>
    /// <param name="unitOfWork">The scoped unit of work that commits the staged payment and envelope.</param>
    /// <param name="outbox">The transactional durable event writer.</param>
    public ProcessPaymentCommandHandler(PaymentLedger ledger, SampleUnitOfWork unitOfWork, ITransactionalOutbox outbox)
    {
        ArgumentNullException.ThrowIfNull(ledger);
        ArgumentNullException.ThrowIfNull(unitOfWork);
        ArgumentNullException.ThrowIfNull(outbox);

        _ledger = ledger;
        _unitOfWork = unitOfWork;
        _outbox = outbox;
    }

    /// <inheritdoc />
    public async Task HandleAsync(
        ProcessPaymentCommand message,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        _unitOfWork.StageWrite(
            $"payment {message.PaymentId} ({message.Amount})",
            () => _ledger.MarkProcessed(message.PaymentId, message.Amount));

        await _outbox.EnqueueAsync(
                new PaymentProcessed(message.PaymentId, message.Amount),
                cancellationToken)
            .ConfigureAwait(false);
    }
}
