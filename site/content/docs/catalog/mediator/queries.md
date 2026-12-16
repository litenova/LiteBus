# Queries

- **ID**: `mediator.queries`
- **Name**: Queries
- **Maturity**: GA
- **Summary**: Executes read models through one main handler, including single-result and stream query paths.
- **Guide**: [Query module](../../concepts/queries.md)

## What It Does

`IQueryMediator` supports `QueryAsync` for `IQuery<TResult>` and `StreamAsync` for `IStreamQuery<TResult>`.

Both paths use single-handler mediation. They share the pre, post, and error stages with commands. Stream queries use `SingleStreamHandlerMediationStrategy`, so the handler returns `IAsyncEnumerable<T>` while the pipeline stages still run around the stream.

## Public Surface

```csharp
public sealed record GetProductQuery(Guid Id) : IQuery<ProductDto>;

public sealed class GetProductQueryHandler : IQueryHandler<GetProductQuery, ProductDto>
{
    public Task<ProductDto> HandleAsync(GetProductQuery query, CancellationToken cancellationToken = default)
        => Task.FromResult(new ProductDto(query.Id, "keyboard"));
}

var dto = await queryMediator.QueryAsync(new GetProductQuery(id), cancellationToken).ConfigureAwait(false);
```

| API | Role |
| --- | --- |
| `IQuery<TResult>` | Single-result query contract |
| `IStreamQuery<TResult>` | Stream query contract |
| `IQueryMediator.QueryAsync<TResult>(...)` | Execute single-result query |
| `IQueryMediator.StreamAsync<TResult>(...)` | Execute stream query |
| `IQueryHandler<TQuery, TResult>` | Main handler for `IQuery<TResult>` |
| `IStreamQueryHandler<TQuery, TResult>` | Main handler for stream query |
| `IQueryMediator.TryQueryAsync` / `IQueryMediator.EvaluateAsync` | Returns a refusal as a `MediationResult<TResult>` value, and evaluates guards and validators as a `MediationDecision` |
| `IQueryGuard<TQuery>` / `IQueryValidator<TQuery>` / `IQueryShortcut<TQuery, TQueryResult>` / `IStreamQueryShortcut<TQuery, TQueryResult>` / `IQueryPreHandler<TQuery>` | Decision and pre stages, in framework-fixed order |
| `IQueryPostHandler<TQuery>` / `IQueryPostHandler<TQuery, TResult>` | Post stage |
| `IStreamQueryPostHandler<TQuery, TResult>` | Post stage for stream queries |
| `IQueryRefusalMapper<TQuery, TResult>` / `IStreamQueryRefusalMapper<TQuery, TResult>` | Refusal mappers for single-result and stream queries |
| `IQueryErrorHandler<TQuery>` / `IQueryErrorHandler<TQuery, TResult>` | Error stage |
| `IQueryCompletionHandler` / `IQueryCompletionHandler<TQuery>` / `IQueryCompletionHandler<TQuery, TQueryResult>` | Completion stage, on every outcome path |
| `QueryModuleBuilder.UseUnitOfWork<TUnitOfWork>()` | Commits the unit of work once per successful query mediation, at `HandlerPriorities.UnitOfWork` |
| `QueryModuleBuilder.UseNoOpUnitOfWork()` / `NoOpUnitOfWork` | Satisfies the query unit-of-work port with a commit that changes no state, for read-only queries |
| `ThrowingQueryValidator<TQuery, TException>` | Migration adapter for a validator whose body still reports failure by throwing |
| `QueryMediatorExtensions.QueryAsync(..., string tag, ...)` | Single-tag query routing sugar |
| `QueryMediatorExtensions.StreamAsync(..., string tag, ...)` | Single-tag stream routing sugar |

## Packages

- `LiteBus.Queries`
- `LiteBus.Queries.Abstractions`
- `LiteBus.Messaging` (transitive runtime dependency)
- `LiteBus.Testing.Mediation` (`TestQueryMediator` test double)

## Requires

- `mediator.module-registration`
- `mediator.handler-pipeline`
- `mediator.mediation-settings`

## Invariants

- One main query handler must resolve after routing filters, at the winning level (direct, else indirect).
- `QueryAsync` and `StreamAsync` throw `ArgumentNullException` for `null` query arguments.
- A shortcut that stops a stream query yields the stream it answered with, which may be an empty sequence. Post-handlers do not run.
- Query handlers are intended for side-effect-free reads.

## Non-Goals

- Automatic caching, pagination, or projection storage.
- Distributed query fan-out across services.
- Durable query replay through inbox/outbox axes.

## Observability

Query mediation is covered by the shared `LiteBus.Mediation` activity source and meter, which record one span per mediation plus duration, count, and decision instruments. Per-stage spans and metrics are opt-in through `MessageModuleBuilder.UseTelemetry`. See [Handler pipeline](handler-pipeline.md) for the instrument table.

Operational alternatives:
- Instrument application query handlers directly.
- Use handler-level logging and timing around `IQueryHandler` implementations.
- Apply analyzer guidance (`LB1003`, `LB1009`, `LB1010`) for query purity and handler registration coverage.

## Test Coverage

### Covered

| Test method | Project |
| --- | --- |
| `Mediating_GetProductQuery_ShouldGoThroughHandlersCorrectly` | `LiteBus.Mediator.UnitTests` |
| `Mediating_StreamProductsQuery_ShouldGoThroughHandlersCorrectly` | `LiteBus.Mediator.UnitTests` |
| `Mediating_StreamQuery_WithNoHandler_ShouldThrowNoHandlerFoundException` | `LiteBus.Mediator.UnitTests` |
| `Mediating_StreamQuery_WithIndirectHandler_ShouldUseBaseTypeHandler` | `LiteBus.Mediator.UnitTests` |
| `QueryAsync_WithNullQuery_ThrowsArgumentNullException` | `LiteBus.Mediator.UnitTests` |
| `StreamAsync_WithNullQuery_ThrowsArgumentNullException` | `LiteBus.Mediator.UnitTests` |

### Untested

- Stream cancellation under heavy asynchronous producer backpressure.
- Per-stage span and metric emission for query mediation under the opt-in telemetry flags.

### Out-of-Scope

- Durable read model refresh and outbox/inbox-backed projections.
- External broker query response patterns.

## References

- [Query module](../../concepts/queries.md)
- [The handler pipeline](../../concepts/handler-pipeline.md)
- [Execution context](../../concepts/execution-context.md)
