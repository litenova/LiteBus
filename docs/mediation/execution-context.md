# Execution Context and Identity

The execution context carries identity, data, and lineage for one mediation from the first guard to the last handler. Guards, handlers, and post-handlers read it through one injected dependency instead of widening the message contract.

Prerequisites: [The Handler Pipeline](pipeline.md) and [Decisions and Refusals](decisions-and-refusals.md).

## Why and When to Use

A cancellation guard often loads the order it protects, and the main handler then needs that same order. Without a shared context, the guard loads the aggregate to decide and the handler loads it again to act. The execution context lets the guard hand the loaded value to the handler within one mediation, with no extra round trip and no change to the command contract.

Use the context for state that belongs to one mediation: a loaded aggregate, the resolved identity, the mediation tags, the start instant, and the lineage of nested calls. Do not use it for business data the caller should supply on the message, for state that must survive the mediation, or as a service locator. A value stored in the context lives until the mediation completes and then disappears.

## Get the Current Context

Take `IExecutionContext` as a constructor dependency. The mediator registers it as a scoped service per mediation, so resolving it returns the context of the current mediation, and the dependency stays visible in the handler signature for readers and tests. Code outside dependency injection reaches the same context through `AmbientExecutionContext.Current`.

Scoped here means per mediation, not per HTTP request. The mediator creates one dispatch scope per mediation, as a sibling of any ambient request scope. A scoped `DbContext` in a handler is therefore a fresh instance, and two sends in one request get two different scoped instances. State that belongs to the message belongs in the context, not in a scoped service.

Resolving `IExecutionContext` outside a mediation throws `NoExecutionContextException`. A singleton must not take the dependency, because no mediation owns it.

```csharp
public sealed class Order
{
    public Order(Guid orderId, string status)
    {
        OrderId = orderId;
        Status = status;
    }

    public Guid OrderId { get; }
    public string Status { get; private set; }

    public void Cancel() => Status = "Cancelled";
}

public sealed record CancelOrder(Guid OrderId) : ICommand;

public sealed class CancelOrderHandler : ICommandHandler<CancelOrder>
{
    private readonly IExecutionContext _context;

    public CancelOrderHandler(IExecutionContext context) => _context = context;

    public Task HandleAsync(CancelOrder command, CancellationToken cancellationToken = default)
    {
        var order = _context.Data.Get<Order>();
        order.Cancel();
        return Task.CompletedTask;
    }
}
```

## Pass Typed Values with Data

`Data` is an `IHandleContextData` store keyed by the CLR type of the value. Use it whenever one stage resolves a value a later stage needs. A guard that can deny is the primary case: if the guard allows the message, the value it loaded is present for the handler.

```csharp
public sealed class CancelOrderGuard : ICommandGuard<CancelOrder>
{
    private readonly IOrderRepository _orders;
    private readonly IOrderAuthorizer _authorizer;

    public CancelOrderGuard(IOrderRepository orders, IOrderAuthorizer authorizer)
    {
        _orders = orders;
        _authorizer = authorizer;
    }

    public async Task<Verdict> DecideAsync(CancelOrder command, CancellationToken cancellationToken = default)
    {
        var order = await _orders.LoadAsync(command.OrderId, cancellationToken).ConfigureAwait(false);

        if (order is null)
        {
            return Verdict.Deny("the order does not exist");
        }

        if (!await _authorizer.MayCancelAsync(order, cancellationToken).ConfigureAwait(false))
        {
            return Verdict.Deny("not permitted to cancel this order");
        }

        AmbientExecutionContext.Current.Data.Set(order);
        return Verdict.Allow;
    }
}
```

| Member | Behavior |
| --- | --- |
| `Set<T>(value)` | Stores the value under `T`, replacing any value already there |
| `Get<T>()` | Returns the value, or throws `HandleContextDataNotFoundException` naming `T` |
| `TryGet<T>(out value)` | Returns `false` instead of throwing when the value is absent |
| `Contains<T>()` and `Remove<T>()` | Presence check and removal for the type slot |
| `Set<T>(key, value)` | Stores the value under `T` and the key |
| `Get<T>(key)` and `TryGet<T>(key, out value)` | Keyed read, throwing or returning `false` when absent |
| `Contains<T>(key)` and `Remove<T>(key)` | Presence check and removal for the keyed slot |

Use `Get<T>` where an earlier stage must have supplied the value, so a missing value fails as the wiring error it is. Use `TryGet<T>` only where the value is genuinely optional. Keyed members throw `ArgumentNullException` when the key is `null`, and keys compare with `object.Equals`, so an identifier value object works as a key directly.

The unkeyed slot holds one value per type. Wrap a primitive in a named record instead of storing a bare `string` that two unrelated stages could both write. Store under a base type or interface by naming the type parameter: `Data.Set<IOrder>(order)`. A keyed entry and the unkeyed entry of the same type are separate slots, so an unkeyed write cannot erase a keyed value.

When one mediation legitimately holds several values of one type, pass a key. A payment command naming a debit account and a credit account stores each under its own identifier:

```csharp
context.Data.Set(command.DebitAccountId, debitAccount);
context.Data.Set(command.CreditAccountId, creditAccount);

var debit = context.Data.Get<PaymentAccount>(command.DebitAccountId);
```

Access is synchronized, so event handlers running in parallel over one context can read and write safely. Two writers racing on the same slot still leave whichever value landed last.

## Pass Unkeyed Values with Items

`Items` is an `IDictionary<string, object>` for string-keyed interop, where the key comes from outside the process or the value is a flag rather than an object. Prefer `Data` for anything with a type worth keying on. With `Items`, both ends invent the string key independently and the cast is unchecked, so define keys as `const string` values in a shared class.

Seed `Items` per call through the mediation settings. The mediator copies the values into the context when the mediation starts, so every stage sees them, and writes a handler makes during the mediation do not flow back into the settings object:

```csharp
var settings = new CommandMediationSettings
{
    Items = { ["TenantId"] = tenantId }
};

await commandMediator.SendAsync(command, settings, cancellationToken).ConfigureAwait(false);
```

Parallel event handlers may read and write `Items` concurrently over one mediation. Two handlers racing on the same key leave whichever value landed last.

## Read HandledAt, Tags, and Cancellation

`HandledAt` is the instant the mediation started, read once from the configured `TimeProvider` when the context is created. Every stage observes the same instant, so a timestamp written by a guard and a duration measured by a post-handler share one clock reading. A nested mediation reads its own instant. Read `HandledAt` instead of writing a pre-handler that stamps a timestamp.

The default clock is `TimeProvider.System`. A host registration of `TimeProvider` wins over that default, and an explicit `UseTimeProvider` call overrides both. Register a fixed clock in tests to pin the instant:

```csharp
builder.Services.AddLiteBus(liteBus => liteBus.AddMessaging(messaging => messaging.UseTimeProvider(fakeClock)));
```

`Tags` carries the routing tags for this mediation, which is how a handler observes the context it was selected for (see [Routing, Filtering, and Generic Handlers](routing-and-dispatch.md)). `CancellationToken` carries the caller decision to abandon the operation. Handlers observe it and stop work when it fires. Cancellation is not a denial: a handler that must refuse the message returns a guard verdict instead.

## Resolve Identity for the Mediation

`Identity` is who the mediation runs for: the calling principal and the tenant the work belongs to. Guards, handlers, and audit actor resolution read the caller from the pipeline instead of from a property every message carries. The mediator resolves one `ExecutionIdentity` per mediation.

An identity carries a `ClaimsPrincipal? Principal`, a `string? TenantId`, and `HasTenant`. `ExecutionIdentity.Anonymous` carries neither value. `ExecutionIdentity.For(principal, tenantId)` builds an identity for a caller, and `ExecutionIdentity.ForTenant(tenantId)` builds a tenant-only identity, as a durable dispatcher restores one from an envelope. A blank tenant builds `Anonymous`, so a missing tenant never arrives as an empty string a check would treat as a value. `ExecutionIdentity.System` declares work the library starts itself, such as an outbox delivery or a recurring firing. `IsSystem` distinguishes it from `Anonymous`: `Anonymous` means no caller is known, and `System` means the mediation runs as the system.

Resolution runs in this order, first match wins:

1. The identity on the mediation request. Set `Identity` on `CommandMediationSettings`, `QueryMediationSettings`, or `EventMediationSettings` when the caller is known only at the call site, such as a job running on behalf of one tenant.
2. The identity of the enclosing mediation, when it is not `Anonymous`. A nested mediation inherits its parent identity. A root mediation started by a boundary carries a cause instead (see the lineage section below), so it never inherits.
3. The `IExecutionIdentityProvider` resolved from the dispatch scope, when the host registered one. The host supplies the ambient caller: ASP.NET Core reads the HTTP user and a tenant claim, and a worker reads its own job context.
4. `ExecutionIdentity.Anonymous`.

```csharp
var settings = new CommandMediationSettings
{
    Identity = ExecutionIdentity.ForTenant(tenantId)
};

await commandMediator.SendAsync(command, settings, cancellationToken).ConfigureAwait(false);
```

Each settings type also offers a tenant-only factory: `CommandMediationSettings.ForTenant(tenantId)`, `QueryMediationSettings.ForTenant(tenantId)`, and `EventMediationSettings.ForTenant(tenantId)`. A blank tenant builds `Anonymous` through the factory as well.

The provider resolves from the dispatch scope, which is a sibling of the request scope rather than a child of it. An implementation that reads a request-scoped principal holder compiles and always observes the default, so every request resolves as `Anonymous` with no error. In ASP.NET Core, bridge through `IHttpContextAccessor` instead: read the principal from the HTTP user and the tenant from a claim, both of which stay available outside the request scope. See [Tenancy](../policies/tenancy.md).

Durable dispatchers restore the tenant only. They set the identity from the envelope tenant, so a reaction runs in the tenant of the fact that caused it. A principal is never persisted on an envelope. Guards that check a permission or a tenant read the resolved identity from the pipeline, and completion handlers read it from the completion context, instead of from a property every message carries.

## Follow Lineage with Parent and Cause

`MessageType` is the runtime type of the message this mediation handles. `Parent` is the context of the enclosing mediation, or `null` for a root mediation. A handler that sends or publishes another message starts a nested mediation whose parent is its own context, and walking `Parent` gives the chain of synchronous calls that led to the current one:

```csharp
IExecutionContext? parent = AmbientExecutionContext.Current.Parent;
Type? outerMessageType = parent?.MessageType;
```

`Cause` is the committed fact that caused a root mediation, carried as a `MediationCause` with a correlation id, a causation id, and a `MediationCauseSource`. It is `null` for a nested mediation and for an application-started root. A boundary that starts a root mediation sets the cause on the mediation settings. The mediator copies it into the new context and leaves `Parent` as `null`, even when an ambient scope exists, so the root never inherits ambient identity and never evaluates nesting rules. `RootMediationScope` clears the ambient context around the boundary call and restores it afterwards, so processor delivery and immediate delivery observe identical lineage.

| Source | Set by |
| --- | --- |
| `MediationCauseSource.Outbox` | The in-process outbox dispatcher, on the processor and immediate paths |
| `MediationCauseSource.Inbox` | The in-process inbox dispatcher |
| `MediationCauseSource.DomainEvent` | A domain event published in process after the commit |
| `MediationCauseSource.RecurringSchedule` | The recurring command pass |
| `MediationCauseSource.Saga` | The saga orchestrator, for step commands |

The enum also declares `ImmediateDispatch`, but no entry point sets it: immediate outbox delivery reports `Outbox` through the same dispatcher as processor delivery.

When an envelope carries no correlation or causation id, the dispatcher falls back to the envelope id. A dispatched reaction therefore always carries a cause: the envelope is the committed fact, and an unstamped envelope starts its own workflow.

Nesting rules decide whether a message may be mediated inside another mediation. The mediator evaluates every registered `IMediationNestingRule` before a nested mediation starts, and the first denial throws `NestedMediationException` before the inner pipeline runs. A root mediation skips rule evaluation, so a composition without nesting rules pays nothing. The built-in command rule is `ForbidNestedCommands()`, which denies a command nested anywhere under another command. A boundary-started mediation carries a cause and no parent, so a command sent from a durable reaction is not nested and stays allowed.

## Suppress Post-Handlers and Replace the Result

`SuppressPostHandlers()` stops the post-handlers that have not run yet. Use it when the work turned out to be a no-op and its reactions should not fire, such as an idempotent payment command that finds the payment already processed and returns the existing result. Suppressing post-handlers does not stop the calling handler and does not change the outcome. The mediation still reports `Succeeded`, because the main handler ran:

```csharp
public sealed record RecordPayment(Guid PaymentId) : ICommand;

public sealed class RecordPaymentHandler : ICommandHandler<RecordPayment>
{
    private readonly IPaymentLedger _ledger;

    public RecordPaymentHandler(IPaymentLedger ledger) => _ledger = ledger;

    public Task HandleAsync(RecordPayment message, CancellationToken cancellationToken = default)
    {
        if (_ledger.AlreadyProcessed(message.PaymentId))
        {
            AmbientExecutionContext.Current.SuppressPostHandlers();
            return Task.CompletedTask;
        }

        _ledger.Record(message.PaymentId);
        return Task.CompletedTask;
    }
}
```

To stop the pipeline before the work happens, use a guard or a shortcut instead. Both return a decision value, so the compiler requires the choice at the point of the decision and later stages cannot run by accident.

A post-handler returns `Task` and has no return path for a new result. It can write a replacement to `MessageResult` instead. The mediator reads `MessageResult` once, after the final post-handler on the normal flow, and a non-null value replaces the main handler result for the caller. The last write wins when several post-handlers write. This applies to commands and queries with a result type. Writing `MessageResult` in a void command or event pipeline is ignored:

```csharp
public sealed record GetOrderSummary(Guid OrderId) : IQuery<OrderSummary>;

public sealed record OrderSummary(Guid OrderId, string Status);

public sealed class TrimOrderStatusPostHandler : IQueryPostHandler<GetOrderSummary, OrderSummary>
{
    private readonly IExecutionContext _context;

    public TrimOrderStatusPostHandler(IExecutionContext context) => _context = context;

    public Task PostHandleAsync(GetOrderSummary query, OrderSummary? messageResult, CancellationToken cancellationToken = default)
    {
        if (messageResult is not null)
        {
            _context.MessageResult = messageResult with { Status = messageResult.Status.Trim() };
        }

        return Task.CompletedTask;
    }
}
```

Most handlers never touch `MessageResult`. The main handler return value reaches the caller directly, and a shortcut supplies its result through the answer it returns.

## Next

- [Tenancy](../policies/tenancy.md) -- the declarations the resolved identity is checked against.
- [Authorization](../policies/authorization.md) -- read the current identity in a guard.
- [Routing, Filtering, and Generic Handlers](routing-and-dispatch.md) -- select handlers with the tags this context carries.
- [The Handler Pipeline](pipeline.md) -- the stages that share one context per mediation.
