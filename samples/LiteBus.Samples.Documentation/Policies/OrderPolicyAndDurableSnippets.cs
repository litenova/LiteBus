using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Checkpoints;
using LiteBus.Commands;
using LiteBus.Commands.Abstractions;
using LiteBus.Commands.Recurring;
using LiteBus.Commands.Recurring.Schedules.Cron;
using LiteBus.Inbox;
using LiteBus.Inbox.Abstractions;
using LiteBus.Inbox.Dispatch.InProcess;
using LiteBus.Inbox.Storage.InMemory;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Authorization;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Messaging.Abstractions.Tenancy;
using LiteBus.Messaging.Authorization;
using LiteBus.Outbox;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.Dispatch.InProcess;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Projections;
using LiteBus.Projections.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Samples.Documentation.Mediation;

namespace LiteBus.Samples.Documentation.Policies;

// <docs-snippet policy-declarations-example>
[TenantRequired]
[Authorized("orders.refund")]
[Audited("orders.refunded", Category = "billing")]
public sealed record RefundOrder(Guid OrderId, decimal Amount, string Reason) : ICommand<Guid>;

public sealed class RefundOrderIdempotencyDefinition : IIdempotencyDefinition<RefundOrder>
{
    public IdempotencyDeclaration Idempotency =>
        IdempotencyDeclaration.KeyedBy<RefundOrder>(command => $"refund:{command.OrderId}")
            with
        { ReplayResult = true };
}

public sealed class RefundOrderHoldDefinition : IHoldDefinition<RefundOrder>
{
    public HoldDeclaration Hold =>
        HoldDeclaration.Exclusive<RefundOrder>(command => $"order:{command.OrderId}");
}
// </docs-snippet>

// <docs-snippet policy-registration-example>
public static class OrderPolicyRegistration
{
    public static void ConfigurePolicies(ILiteBusBuilder liteBus)
    {
        liteBus.AddMessaging(messaging =>
        {
            messaging.UseTenancy();
            messaging.UseHolds();
            messaging.AddAuthorizationPolicies(policies =>
            {
                policies.Add(
                    "orders.refund",
                    MessagePolicy.All(
                        MessagePolicy.SignedIn(),
                        MessagePolicy.Permission("orders:refund"),
                        MessagePolicy.RecentSignIn(TimeSpan.FromMinutes(15))));
            });
        });

        liteBus.AddAuditing(auditing => auditing
            .Capture(AuditCapture.WithChange())
            .UseHashChain(chain => chain.CheckpointWhen(CheckpointPolicies.EveryRecords(100))));
    }
}
// </docs-snippet>

// <docs-snippet context-loader-and-try-send>
public sealed record LoadedOrder(Guid OrderId, string Status, decimal TotalAmount);

public sealed class RefundOrderContextLoader : ICommandContextLoader<RefundOrder, LoadedOrder?>
{
    private readonly IOrderReadStore _orders;

    public RefundOrderContextLoader(IOrderReadStore orders) => _orders = orders;

    public async Task<LoadedOrder?> LoadAsync(
        RefundOrder command,
        CancellationToken cancellationToken = default)
    {
        var summary = await _orders.FindAsync(command.OrderId, cancellationToken).ConfigureAwait(false);
        return summary is null
            ? null
            : new LoadedOrder(summary.OrderId, summary.Status, summary.TotalAmount);
    }
}

public static class DecisionUsage
{
    public static async Task<bool> CanShowRefundButtonAsync(
        ICommandMediator commands,
        Guid orderId,
        decimal amount,
        CancellationToken cancellationToken)
    {
        var decision = await commands.EvaluateAsync(new RefundOrder(orderId, amount, "preview"), cancellationToken: cancellationToken).ConfigureAwait(false);
        return decision.IsAllowed;
    }

    public static Task<MediationResult<Guid>> TryRefundAsync(
        ICommandMediator commands,
        RefundOrder command,
        CancellationToken cancellationToken)
        => commands.TrySendAsync(command, cancellationToken: cancellationToken);
}
// </docs-snippet>

// <docs-snippet durable-inbox-outbox-quickstart>
public sealed record ProcessOrderRefund(Guid OrderId, decimal Amount, string Reason) : ICommand;

public static class DurableQuickstartRegistration
{
    public static void ConfigureDurable(ILiteBusBuilder liteBus)
    {
        liteBus.AddMessaging(_ => { });

        liteBus.AddInbox(inbox =>
        {
            inbox.Contracts.Register<ProcessOrderRefund>("orders.commands.process-refund", 1);
            inbox.UseInMemoryStorage();
            inbox.UseInProcessDispatch();
            inbox.EnableInboxProcessor();
        });

        liteBus.AddOutbox(outbox =>
        {
            outbox.Contracts.Register<OrderShipped>("orders.events.shipped", 1);
            outbox.UseInMemoryStorage();
            outbox.UseInProcessDispatch();
            outbox.EnableOutboxProcessor();
        });
    }

    public static Task<InboxReceipt<ProcessOrderRefund>> DeferRefundAsync(
        IInbox inbox,
        Guid orderId,
        decimal amount,
        string reason,
        CancellationToken cancellationToken)
    {
        return inbox.AcceptAsync(
            InboxAcceptItem<ProcessOrderRefund>.From(
                new ProcessOrderRefund(orderId, amount, reason),
                InboxAcceptMetadata.Immediate with
                {
                    Idempotency = new Idempotency.Keyed($"refund:{orderId}")
                }),
            cancellationToken);
    }
}
// </docs-snippet>

// <docs-snippet projection-and-recurring>
public sealed record OrderListReadModel(Guid OrderId, string Carrier, string TrackingNumber);

public sealed class OrderShipmentProjection : IProjection<OrderListReadModel, Guid, OrderShipped>
{
    public IReadOnlyList<ProjectionWrite<OrderListReadModel, Guid>> Project(OrderShipped @event) =>
    [
        new ProjectionWrite<OrderListReadModel, Guid>.Upsert(
            @event.OrderId,
            new OrderListReadModel(@event.OrderId, @event.Carrier, @event.TrackingNumber))
    ];
}

public sealed record SweepExpiredOrderHolds : ICommand;

public static class RecurringAndProjectionRegistration
{
    public static void Configure(ILiteBusBuilder liteBus)
    {
        liteBus.AddCommands(commands =>
        {
            commands.RegisterFromAssembly(typeof(SweepExpiredOrderHolds).Assembly);
            commands.AddRecurring(
                static () => new SweepExpiredOrderHolds(),
                host => host.Schedule = CronSchedules.FromExpression("*/5 * * * *", TimeZoneInfo.Utc));
        });

        liteBus.AddProjections(projections =>
        {
            projections.RegisterFromAssembly(typeof(OrderShipmentProjection).Assembly);
        });
    }
}
// </docs-snippet>
