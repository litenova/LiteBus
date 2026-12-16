# Autofac

`LiteBus.Runtime.Extensions.Autofac` registers LiteBus in an Autofac container through one `AddLiteBus` extension on `ContainerBuilder`. The per-module `*.Extensions.Autofac` packages are reference-only install shells, with one NuGet ID per semantic module, so each module can be referenced the same way as with Microsoft dependency injection.

## Install

Reference `LiteBus.Runtime.Extensions.Autofac` for the container bridge. Reference a per-module shell package such as `LiteBus.Messaging.Extensions.Autofac`, `LiteBus.Commands.Extensions.Autofac`, `LiteBus.Events.Extensions.Autofac`, `LiteBus.Queries.Extensions.Autofac`, or `LiteBus.Auditing.Extensions.Autofac` when the application references modules by their extension packages.

## Register

```csharp
var builder = new ContainerBuilder();

builder.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(_ => { });
    liteBus.AddCommands(commands => commands.RegisterFromAssembly(typeof(Program).Assembly));
});

var container = builder.Build();
```

`AddLiteBus` on `ContainerBuilder` takes the same `Action<ILiteBusBuilder>` configuration as the Microsoft dependency injection `AddLiteBus`, returns the `ContainerBuilder` for chaining, and registers the LiteBus modules, manifest entries, and hosted-service bridges against the Autofac container. The generic host bridges in `LiteBus.Runtime.Extensions.Autofac.Hosting` apply the collected manifest after the container builds. See [AddLiteBus (Autofac)](../catalog/hosting/add-lite-bus-autofac.md) and [Autofac Hosting Bridge](../catalog/hosting/autofac-hosting-bridge.md) for registration details, lifetimes, and disposal.

## Related Docs

- [AddLiteBus (Autofac)](../catalog/hosting/add-lite-bus-autofac.md)
- [Autofac Hosting Bridge](../catalog/hosting/autofac-hosting-bridge.md)
- [Dependency Graph](../architecture/dependency-graph.md)
