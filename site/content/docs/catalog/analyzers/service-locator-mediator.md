# Service Locator Mediator Resolution

## Header

- **ID**: `analyzers.service-locator-mediator`
- **Diagnostics**: `LB1035` (Warning)
- **Maturity**: GA
- **Summary**: Reports handlers and application services that resolve `ICommandMediator`, `IQueryMediator`, `IEventMediator`, or `IMessageMediator` from `IServiceProvider` instead of constructor injection.

## Purpose

Calling `IServiceProvider.GetService` or `GetRequiredService` for a LiteBus mediator inside a handler or application service hides the dependency from constructor inspection and bypasses compile-time rules such as `LB1003` (query handler purity) and `LB1023` (nested mediation in command handlers). Injecting the mediator through the constructor keeps dependencies explicit and visible to analyzers.

## Trigger Conditions

`LB1035` reports any invocation of `IServiceProvider.GetService` or `IServiceProvider.GetRequiredService` (generic or `typeof(...)` overload) targeting `ICommandMediator`, `IQueryMediator`, `IEventMediator`, or `IMessageMediator` inside:

- Any LiteBus handler or pipeline stage type (main handlers, pre-handlers, post-handlers, completion handlers, guards, validators, parsers, shortcuts, error handlers, refusal mappers, and context loaders), regardless of assembly or namespace.
- Application service types outside excluded composition, hosting, infrastructure, and test contexts.

Composition roots (`Program`, `Startup`, `Main`, DI extension classes, methods taking `IServiceCollection` / `IHostBuilder` / `ILiteBusBuilder` / `IModuleConfiguration`), hosting and module infrastructure (`IHostedService`, `IBackgroundService`, `IModule`, `IApplicationModule`, `IStartupTask`, `IDiagnosticCheck`), platform/infrastructure/hosting/web-API/testing assemblies and namespaces, and test projects or test helpers are excluded so legitimate host wiring and test fixtures stay silent.

## Bad Example

```csharp
public sealed class OrderService
{
    private readonly IServiceProvider _services;

    public OrderService(IServiceProvider services) => _services = services;

    public Task PlaceAsync(PlaceOrderCommand command, CancellationToken cancellationToken)
    {
        // LB1035: resolves ICommandMediator through IServiceProvider.GetRequiredService
        var mediator = _services.GetRequiredService<ICommandMediator>();
        return mediator.SendAsync(command, cancellationToken);
    }
}
```

## Good Example

```csharp
public sealed class OrderService
{
    private readonly ICommandMediator _commands;

    public OrderService(ICommandMediator commands) => _commands = commands;

    public Task PlaceAsync(PlaceOrderCommand command, CancellationToken cancellationToken)
        => _commands.SendAsync(command, cancellationToken);
}
```

## Packages

- `LiteBus.Analyzers`

## References

- [Analyzers](../../reference/analyzers.md)
- [Query Handler Purity](query-handler-purity.md)
- [Nested Mediation in Command Handler](nested-mediation-in-command-handler.md)
