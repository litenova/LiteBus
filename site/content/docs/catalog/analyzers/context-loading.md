# Context Loading

## Header

- **ID**: `analyzers.context-loading`
- **Diagnostics**: `LB1033` (Warning), `LB1034` (Warning)
- **Maturity**: GA
- **Summary**: Reports handlers injecting `IMessageContext<TContext>` and enriched projections declaring a `TContext` when zero (`LB1033`) or multiple (`LB1034`) context loaders match the `(TMessage, TContext)` pair in the compilation or referenced assemblies.

## Purpose

A handler taking `IMessageContext<TContext>` through its constructor or an enriched projection implementing `IEnrichedProjection<TReadModel, TKey, TEvent, TContext>` or `IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext>` relies on a context loader running at `PreStage.ContextLoad` to populate `LoadedContext<TContext>` on the active execution context. When no loader exists for `(TMessage, TContext)`, reading `Value` fails at runtime; when multiple loaders match the same pair, later loaders overwrite earlier ones.

`LB1033` and `LB1034` report both mistakes at build time alongside the startup composition validator (`MessageContextCompositionValidator`), which raises `PipelineContractException` at host startup.

## Trigger Conditions

- **`LB1033`**: A concrete main, post, or completion handler injects `IMessageContext<TContext>` through a public constructor, or a concrete type implements `IEnrichedProjection<TReadModel, TKey, TEvent, TContext>` or `IEnrichedStatefulProjection<TReadModel, TKey, TEvent, TContext>`, and zero concrete `IMessageContextLoader<TMessage, TContext>` (or axis variant `ICommandContextLoader`, `IQueryContextLoader`, `IEventContextLoader`) implementations in the compilation or eligible referenced assemblies cover `(TMessage, TContext)` via direct, base-type, marker-interface, or matching open-generic assignment.
- **`LB1034`**: More than one matching context loader covers the same `(TMessage, TContext)` pair requested by a handler or enriched projection.

Both rules report once at compilation end (`CompilationEnd`). Pre-handlers are not reported by `LB1033`.

## Bad Example

```csharp
public sealed record OrderContext(string CustomerId);
public sealed record ShipOrderCommand(Guid OrderId) : ICommand;

// LB1033: no ICommandContextLoader<ShipOrderCommand, OrderContext> exists in the compilation
public sealed class ShipOrderCommandHandler : ICommandHandler<ShipOrderCommand>
{
    public ShipOrderCommandHandler(IMessageContext<OrderContext> context) { }

    public Task HandleAsync(ShipOrderCommand message, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
```

## Good Example

```csharp
public sealed record OrderContext(string CustomerId);
public sealed record ShipOrderCommand(Guid OrderId) : ICommand;

public sealed class ShipOrderContextLoader : ICommandContextLoader<ShipOrderCommand, OrderContext>
{
    public Task<OrderContext> LoadAsync(ShipOrderCommand message, CancellationToken cancellationToken = default)
        => Task.FromResult(new OrderContext("cust-1"));
}

public sealed class ShipOrderCommandHandler : ICommandHandler<ShipOrderCommand>
{
    public ShipOrderCommandHandler(IMessageContext<OrderContext> context) { }

    public Task HandleAsync(ShipOrderCommand message, CancellationToken cancellationToken = default)
        => Task.CompletedTask;
}
```

## Packages

- `LiteBus.Analyzers`

## References

- [The Handler Pipeline](../../concepts/handler-pipeline.md#context-loading)
- [Projections](../../reliable-messaging/projections.md#enriched-projections)
- [Analyzers](../../reference/analyzers.md)
