using System.Runtime.CompilerServices;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Queries.Abstractions;

namespace LiteBus.Samples.Documentation.Mediation;

// <docs-snippet order-command-and-handler>
public sealed record PlaceOrder(Guid CustomerId, decimal TotalAmount) : ICommand<Guid>;

public sealed class PlaceOrderValidator : ICommandValidator<PlaceOrder>
{
    public Task<Validity> ValidateAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        if (command.CustomerId == Guid.Empty)
            return Task.FromResult(Validity.Invalid("CustomerId is required.", nameof(command.CustomerId)));

        if (command.TotalAmount <= 0m)
            return Task.FromResult(Validity.Invalid("TotalAmount must be positive.", nameof(command.TotalAmount)));

        return Task.FromResult(Validity.Valid);
    }
}

public sealed class PlaceOrderHandler : ICommandHandler<PlaceOrder, Guid>
{
    private readonly IOrderGateway _orders;

    public PlaceOrderHandler(IOrderGateway orders) => _orders = orders;

    public async Task<Guid> HandleAsync(PlaceOrder command, CancellationToken cancellationToken = default)
    {
        var orderId = Guid.NewGuid();
        await _orders.CreateAsync(orderId, command.CustomerId, command.TotalAmount, cancellationToken).ConfigureAwait(false);
        return orderId;
    }
}
// </docs-snippet>

// <docs-snippet order-query-and-stream>
public sealed record OrderSummary(Guid OrderId, decimal TotalAmount, string Status);

public sealed record GetOrderSummary(Guid OrderId) : IQuery<OrderSummary?>;

public sealed record StreamCustomerOrders(Guid CustomerId) : IStreamQuery<OrderSummary>;

public sealed class GetOrderSummaryHandler : IQueryHandler<GetOrderSummary, OrderSummary?>
{
    private readonly IOrderReadStore _readStore;

    public GetOrderSummaryHandler(IOrderReadStore readStore) => _readStore = readStore;

    public Task<OrderSummary?> HandleAsync(GetOrderSummary query, CancellationToken cancellationToken = default)
        => _readStore.FindAsync(query.OrderId, cancellationToken);
}

public sealed class StreamCustomerOrdersHandler : IStreamQueryHandler<StreamCustomerOrders, OrderSummary>
{
    private readonly IOrderReadStore _readStore;

    public StreamCustomerOrdersHandler(IOrderReadStore readStore) => _readStore = readStore;

    public async IAsyncEnumerable<OrderSummary> StreamAsync(
        StreamCustomerOrders query,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var order in _readStore.StreamByCustomerAsync(query.CustomerId, cancellationToken).ConfigureAwait(false))
            yield return order;
    }
}
// </docs-snippet>

// <docs-snippet order-event-and-handlers>
public sealed record OrderShipped(Guid OrderId, string Carrier, string TrackingNumber);

public sealed class RecordShipmentNotification : IEventHandler<OrderShipped>
{
    private readonly IShipmentNotifier _notifier;

    public RecordShipmentNotification(IShipmentNotifier notifier) => _notifier = notifier;

    public Task HandleAsync(OrderShipped @event, CancellationToken cancellationToken = default)
        => _notifier.SendTrackingEmailAsync(@event.OrderId, @event.TrackingNumber, cancellationToken);
}

public sealed class ReleaseRefundedInventory
    : IEventHandler<OrderRefundSucceeded>, IEventHandler<OrderRefundSettledManually>
{
    private readonly IInventoryReservations _inventory;

    public ReleaseRefundedInventory(IInventoryReservations inventory) => _inventory = inventory;

    public Task HandleAsync(OrderRefundSucceeded @event, CancellationToken cancellationToken = default)
        => _inventory.ReleaseAsync(@event.OrderId, cancellationToken);

    public Task HandleAsync(OrderRefundSettledManually @event, CancellationToken cancellationToken = default)
        => _inventory.ReleaseAsync(@event.OrderId, cancellationToken);
}
// </docs-snippet>

// <docs-snippet direct-mediation-example>
public sealed record LookupCurrencyRate(string CurrencyCode) : IReadOnlyMessage, IProducesResult<decimal>;

public sealed record StreamExchangeRates(string BaseCurrency) : IReadOnlyMessage, IStreamMessage<decimal>;

public sealed class LookupCurrencyRateHandler : IAsyncMessageHandler<LookupCurrencyRate, decimal>
{
    public Task<decimal> HandleAsync(LookupCurrencyRate message, CancellationToken cancellationToken = default)
        => Task.FromResult(message.CurrencyCode == "EUR" ? 1.00m : 1.08m);
}

public static class DirectMediationUsage
{
    public static async Task<MediationResult<string>> QuoteAsync(
        IMessageMediator mediator,
        string currency,
        CancellationToken cancellationToken)
    {
        var result = await mediator.TryMediateAsync(new LookupCurrencyRate(currency), cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Map(rate => $"{currency}: {rate:0.00}");
    }
}
// </docs-snippet>

// <docs-snippet command-batch-and-nesting>
public sealed record CloseBillingDay(DateOnly BusinessDay) : ICommand;
public sealed record AccruePlatformFees(DateOnly BusinessDay) : ICommand;

public static class BillingBatchUsage
{
    public static Task<CommandBatchResult> RunDailyCloseAsync(
        ICommandBatchMediator batches,
        DateOnly businessDay,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ICommand> commands =
        [
            new CloseBillingDay(businessDay),
            new AccruePlatformFees(businessDay),
        ];

        return batches.TrySendManyAsync(commands, cancellationToken: cancellationToken);
    }

    public static void ConfigureNestingGuards(CommandModuleBuilder commands)
    {
        commands
            .RegisterFromAssembly(typeof(PlaceOrder).Assembly)
            .ForbidNestedCommands()
            .ForbidMultipleCommandsPerScope();
    }
}
// </docs-snippet>

public sealed record OrderRefundSucceeded(Guid OrderId);
public sealed record OrderRefundSettledManually(Guid OrderId);

public interface IOrderGateway
{
    Task CreateAsync(Guid orderId, Guid customerId, decimal totalAmount, CancellationToken cancellationToken);
}

public interface IOrderReadStore
{
    Task<OrderSummary?> FindAsync(Guid orderId, CancellationToken cancellationToken);
    IAsyncEnumerable<OrderSummary> StreamByCustomerAsync(Guid customerId, CancellationToken cancellationToken);
}

public interface IShipmentNotifier
{
    Task SendTrackingEmailAsync(Guid orderId, string trackingNumber, CancellationToken cancellationToken);
}

public interface IInventoryReservations
{
    Task ReleaseAsync(Guid orderId, CancellationToken cancellationToken);
}
