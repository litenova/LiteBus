namespace LiteBus.Samples.Documentation.Orders;

// <docs-snippet efcore-outbox-event>
/// <summary>
///     Announces that an order was placed and stored in the outbox.
/// </summary>
public sealed record OrderSubmitted
{
    /// <summary>
    ///     Identifier of the order that was placed.
    /// </summary>
    public Guid OrderId { get; init; }
}
// </docs-snippet>
