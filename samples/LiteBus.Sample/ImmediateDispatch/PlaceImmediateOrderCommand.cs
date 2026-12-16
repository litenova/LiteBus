using LiteBus.Auditing.Abstractions;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Sample.ImmediateDispatch;

/// <summary>
///     Requests placement of one order whose event is dispatched immediately after the commit.
/// </summary>
/// <param name="OrderId">The order identifier.</param>
/// <param name="Amount">The order amount.</param>
[Audited("orders.place-immediate-order", Category = "money", TargetKind = "order")]
[MessageContract("orders.place-immediate-order", 1)]
public sealed record PlaceImmediateOrderCommand(Guid OrderId, decimal Amount) : ICommand;
