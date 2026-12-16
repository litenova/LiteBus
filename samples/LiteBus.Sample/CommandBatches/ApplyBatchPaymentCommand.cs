using LiteBus.Auditing.Abstractions;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Sample.CommandBatches;

/// <summary>
///     Requests processing of one payment inside a command batch.
/// </summary>
/// <param name="PaymentId">The payment identifier.</param>
/// <param name="Amount">The payment amount.</param>
[Audited("payments.apply-batch-payment", Category = "money", TargetKind = "payment")]
[MessageContract("payments.apply-batch-payment", 1)]
public sealed record ApplyBatchPaymentCommand(Guid PaymentId, decimal Amount) : ICommand;
