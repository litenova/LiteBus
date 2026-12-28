# Queries and Streaming

A query asks LiteBus to read state and return a result without changing it. Use a single-result query for one value and a streaming query when the result set is large enough to process item by item.

Prerequisites: [Core Mediation](README.md), and [Commands](commands.md) if the write side of mediation is new to you.

## Why and When to Use

A read still needs structure: guards and validators run first, a cached answer can replace the handler, and scoped read dependencies dispose when the call ends. A query gives you that pipeline with a contract that the handler changes nothing. Choose a query when the caller asks for current state and owns the decision that follows. Name queries for the data they return, such as `GetOrderSummary`.

Do not use a query when:

- The handler must change state. Model the operation as a command; see [Commands](commands.md).
- The operation announces a fact to many subscribers. Use an [Event](events.md) instead.
- The caller needs a write outcome from the same call. Send a command and return the value from the command handler.

### Stream or Return a Page

| Choose | When |
| --- | --- |
| Single result or page | The set is bounded, the caller consumes it whole, or the caller needs counts, totals, or random access |
| Stream | The set is large, latency matters per item, or the caller processes each item as it arrives |

Returning the stream directly from an ASP.NET Core action lets the framework serialize each item as it arrives, so the action never holds the whole result set. Return a page when the caller must materialize the set anyway, for example to count it, sort it in memory, or send it in one response body.

## Define and Handle a Query

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Mediation/OrderMediationSnippets.cs#order-query-and-stream -->
```csharp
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
```

Every query returns a result. Use `IQuery<TResult>` for one awaitable value and `IStreamQuery<TResult>` for an async stream of values.

| Query contract | Handler interface | Handler method |
| --- | --- | --- |
| `IQuery<TResult>` | `IQueryHandler<TQuery, TResult>` | `Task<TResult> HandleAsync(TQuery, CancellationToken)` |
| `IStreamQuery<TResult>` | `IStreamQueryHandler<TQuery, TResult>` | `IAsyncEnumerable<TResult> StreamAsync(TQuery, CancellationToken)` |

Each query has exactly one handler. Mediation throws `NoHandlerFoundException` when no handler survives filtering and `MultipleHandlerFoundException` when more than one handler at the winning level survives. Direct handlers win whenever any survive, handlers registered for a base type apply only when no direct handler survives, and both exceptions name the runtime type of the message even when the caller typed it as `IQuery`. The no-side-effects rule is a discipline you keep: when a handler writes, model the operation as a command instead.

Return DTOs shaped for the consumer and keep domain types out of the read model. Write a stream handler as an iterator and mark the token with `[EnumeratorCancellation]` so the token the caller passes to `StreamAsync` flows into the handler `await foreach`.

## Send a Query

Inject `IQueryMediator`. Call `QueryAsync` for a single result and `StreamAsync` for a stream:

```csharp
public sealed class OrderQueries
{
    private readonly IQueryMediator _queries;

    public OrderQueries(IQueryMediator queries) => _queries = queries;

    public Task<OrderSummary?> FindAsync(Guid orderId, CancellationToken cancellationToken)
        => _queries.QueryAsync(new GetOrderSummary(orderId), cancellationToken: cancellationToken);

    public IAsyncEnumerable<OrderSummary> DownloadAsync(Guid customerId, CancellationToken cancellationToken)
        => _queries.StreamAsync(new StreamCustomerOrders(customerId), cancellationToken: cancellationToken);
}
```

`QueryAsync` throws on denial and validation failure, and `TryQueryAsync` returns those refusals as an outcome value for a routine branch; a fault still throws. `EvaluateAsync` runs only the guard and validator stages and executes nothing. See [Decisions and Refusals](decisions-and-refusals.md). Pass `QueryMediationSettings` to filter handlers per call through `Routing.Tags` or `Routing.HandlerPredicate`; see [Routing, Filtering, and Generic Handlers](routing-and-dispatch.md).

### Enumerate a Stream Once

A stream returned by `StreamAsync` is single-enumeration and holds its dispatch scope until enumeration ends:

- Enumerate the returned stream once. A second enumeration throws `InvalidOperationException`.
- The dispatch scope is created lazily on first resolution and disposed when enumeration completes or the enumerator is disposed. Stop early inside `await foreach` and the enumerator disposes with the loop.
- A stream you never enumerate, or abandon before the first move, keeps the ambient context and every scoped handler dependency alive until collection. Enumerate promptly or do not request the stream.
- Cancelling the enumerator cancels the guard, shortcut, and post-handler stages the stream runs, because the stream links the enumerator token with the mediation token.

## Keep Query Handlers Read-Only

`IQuery` derives from `IReadOnlyMessage`, the marker for a message whose handling only reads state. A custom message mediated directly through `IMessageMediator` may implement `IReadOnlyMessage` to declare read-only semantics without adopting the query axis; see [Direct Message Mediation](direct-mediation.md). Command handlers may mediate read-only messages without violating the nested-mediation rule, because a nested read creates no nested unit of work; see [Commands](commands.md).

Analyzer LB1003 enforces the read-only contract at build time. It reports a query handler, a stream query handler, or an `IReadOnlyMessage` handler that depends on command, command batch, event, inbox, outbox, or transport publisher APIs through its constructor. Keep query handlers on read stores and read repositories, and move every write behind a command handler. The reference page lists the rule with the other handler rules in [Roslyn Analyzers](../reference/analyzers.md).

A shortcut can also answer a query without running its handler, for a cache hit or a precomputed summary:

```csharp
public interface IOrderSummaryCache
{
    Task<OrderSummary?> TryGetAsync(Guid orderId, CancellationToken cancellationToken);
}

public sealed class OrderSummaryCacheLookup : IQueryShortcut<GetOrderSummary, OrderSummary?>
{
    private readonly IOrderSummaryCache _cache;

    public OrderSummaryCacheLookup(IOrderSummaryCache cache) => _cache = cache;

    public async Task<Shortcut<OrderSummary?>> TryAnswerAsync(
        GetOrderSummary query,
        CancellationToken cancellationToken = default)
    {
        var cached = await _cache.TryGetAsync(query.OrderId, cancellationToken);

        return cached is null
            ? Shortcut<OrderSummary?>.None
            : Shortcut<OrderSummary?>.Answer(cached, "served from cache");
    }
}
```

The answer is typed over the query result, and an answered query reports `MediationOutcome.Answered`, which an audit trail records as a success because nothing was refused. Refusing a read is a separate decision: implement `IQueryGuard<TQuery>` and return `Verdict.Deny(reason)`, which reports `MediationOutcome.Denied`. LiteBus runs every guard before any shortcut, so a cached answer never reaches a caller a guard would have refused. See [The Handler Pipeline](pipeline.md) for the stage order.

## Read Without a Transaction

Register handlers with `AddQueries` and a module builder action, as with commands. When the query pipeline requires an `IUnitOfWork` registration but the handlers only read, or commit through another axis, call `UseNoOpUnitOfWork()` instead of registering a transaction the query never needs:

```csharp
public static void RegisterOrderQueries(ILiteBusBuilder registry)
{
    registry.AddQueries(queries => queries
        .RegisterFromAssembly(typeof(GetOrderSummary).Assembly)
        .UseNoOpUnitOfWork());
}
```

The normal query completion stage still runs and calls `NoOpUnitOfWork.CommitAsync`, which completes without changing state. Calling any `UseUnitOfWork` overload twice on one builder, including after `UseNoOpUnitOfWork()`, fails composition. The limit is one registration per axis, so the command module may still register a different unit of work type.

## Next

- [Events](events.md): publish committed facts to zero or more handlers.
- [The Handler Pipeline](pipeline.md): guards, shortcuts, and stage order for reads.
- [Direct Message Mediation](direct-mediation.md): custom read-only messages outside the query axis.
