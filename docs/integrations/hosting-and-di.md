# Hosting, Dependency Injection, and OpenTelemetry

You compose LiteBus with Microsoft DI or Autofac, run host work from the manifest, and export traces and metrics with OpenTelemetry. One `AddLiteBus` call builds every module, registers the host manifest, and applies the generic host bridge for the container in use. Processors, schema checks, recurring loops, and diagnostic probes then run from that manifest instead of from host code you write by hand.

Prerequisites: [ASP.NET Core Integration](aspnetcore.md) and [Execution Context and Identity](../mediation/execution-context.md).

## Why and When to Use

Modules register work that must run after composition: schema initializers run once at startup, inbox and outbox processors poll for the life of the host, recurring commands send on a schedule, and diagnostic probes answer health queries. Each loop opens a fresh dispatch scope per leased envelope and resolves handlers from that scope. Without a manifest, each host wires those loops itself, starts them in the wrong order, and resolves scoped services from the wrong scope.

You use Microsoft dependency injection when the host already standardizes on `IServiceCollection`, which covers most ASP.NET Core and generic host applications. You use Autofac when the host standardizes on an Autofac container, or when a module needs Autofac lifetimes and decorators. Both paths take the same `Action<ILiteBusBuilder>` configuration, build the same modules in dependency order, and apply the same manifest to a generic host. Choose the container your application already uses. Do not compose both containers in one host.

You register application modules when a modular monolith keeps handlers, contracts, and recurring jobs in separate assemblies. You register everything centrally in small hosts, and you move each assembly contribution into its own `IApplicationModule` when the central call grows past the assemblies it names.

| Decision | Choose | Reason |
| --- | --- | --- |
| Container | Microsoft DI or Autofac | Match the container the host already uses |
| Host work | Manifest registration | Startup order and failure behavior stay fixed |
| Composition source | Central call or application modules | Assembly owns its registrations at scale |
| Telemetry | Per-axis OpenTelemetry packages | Install only axes the host composes |

## Register with Microsoft Dependency Injection

Reference `LiteBus.Runtime.Extensions.Microsoft.DependencyInjection` for the `AddLiteBus` extension on `IServiceCollection`. The per-module `*.Extensions.Microsoft.DependencyInjection` shell packages reference the runtime adapter transitively, so a host that references modules by their extension packages gets `AddLiteBus` from the same install. `AddLiteBus` runs your configuration action against an `ILiteBusBuilder`, builds every module in dependency order, runs composition validations, registers `LiteBusHostManifest` as a singleton, and applies the Microsoft hosting bridge from `LiteBus.Runtime.Extensions.Microsoft.Hosting`. Calling `AddLiteBus` twice on one service collection throws `ModuleCompositionException`, because each collection hosts a single composition.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `AddLiteBus` once | Required | No modules, manifest, or hosted loops register |
| `AddMessaging` | Required | Dependent modules fail composition |
| One storage module per axis | Required for durable axes | Module build throws naming the missing storage |
| One dispatcher per axis | Required with a processor | Processor enablement fails module build |
| Handler registration | Required per handler | Mediation finds no handler for the message |

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(_ => { });
    liteBus.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);
    });
    liteBus.AddInbox(inbox =>
    {
        inbox.Contracts.Register<PlaceOrderCommand>("orders.commands.place", 1);
        inbox.UseInMemoryStorage();
        inbox.UseInProcessDispatch();
        inbox.EnableInboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
    });
    liteBus.AddOutbox(outbox =>
    {
        outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
        outbox.UseInMemoryStorage();
        outbox.UseInProcessDispatch();
        outbox.EnableOutboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
        outbox.EnableCleanup(cleanup =>
        {
            cleanup.Interval = TimeSpan.FromHours(1);
            cleanup.Retention = TimeSpan.FromDays(30);
        });
    });
});
```

Replace `UseInMemoryStorage()` with the storage adapter for the deployment, such as a PostgreSQL or EF Core adapter. Keep exactly one storage module and exactly one dispatcher module on each builder. Register storage, dispatch, and processor hosting inside the parent builder with `Use*` and `Enable*` calls. The builder records your choices before module build, so the order of calls inside the lambda does not change the resolved path.

The Microsoft hosting bridge registers each manifest startup task and background service type as a singleton, unless a module registered the type with a factory or an instance. It then registers one `IHostedService`, a `LiteBusHostOrchestrator`, that resolves every startup task and background service from the provider. Startup tasks run sequentially before any background loop starts. A startup task that throws fails host startup and no background loop starts. A background loop that throws unexpectedly requests application stop through `IHostApplicationLifetime.StopApplication()` and rethrows for the host to observe. Call `ValidateLiteBusHost()` on a built provider to resolve manifest entries and hosted services without starting the host, for a startup probe in tests or deployment checks.

## Register with Autofac and Run on the Generic Host

Reference `LiteBus.Runtime.Extensions.Autofac` for the `AddLiteBus` extension on `ContainerBuilder`. The per-module `*.Extensions.Autofac` packages are reference-only install shells, with one NuGet ID per semantic module, so each module can be referenced the same way as with Microsoft dependency injection. The Autofac package references `LiteBus.Runtime.Extensions.Autofac.Hosting`, the generic host bridge package. `AddLiteBus` on `ContainerBuilder` takes the same `Action<ILiteBusBuilder>` configuration as the Microsoft DI overload, returns the `ContainerBuilder` for chaining, and throws `ModuleCompositionException` when called twice on one builder.

```csharp
var builder = new ContainerBuilder();

builder.AddLiteBus(liteBus =>
{
    liteBus.AddMessaging(_ => { });
    liteBus.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);
    });
    liteBus.AddOutbox(outbox =>
    {
        outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
        outbox.UseInMemoryStorage();
        outbox.UseInProcessDispatch();
        outbox.EnableOutboxProcessor(host => host.PollInterval = TimeSpan.FromSeconds(1));
    });
});

var container = builder.Build();
```

`AddLiteBus` applies the Autofac hosting bridge during composition. It registers `LiteBusHostManifest` as a single instance. It registers every diagnostic probe type from the manifest. It calls `RegisterBackgroundServices` from `LiteBus.Runtime.Extensions.Autofac.Hosting` with the manifest startup tasks, background services, and dependency registry. That bridge registers each implementation type as a single instance unless a module registered the type with a factory or an instance, and registers one orchestrator as `IHostedService` that resolves the manifest types and the optional `IHostApplicationLifetime` from the container. The bridge extensions are public for direct use with a hand-built list:

```csharp
builder.RegisterBackgroundServices(
    manifest.StartupTasks,
    manifest.BackgroundServices);
```

`RegisterDiagnosticChecks` on `ContainerBuilder` from the same hosting package registers probe implementation types by descriptor list and refuses a type listed under two probe names or two types sharing one probe name.

Plug the container into a generic host with the Autofac service provider factory from the `Autofac.Extensions.DependencyInjection` package, which is an Autofac package rather than a LiteBus package. The single orchestrator then runs startup tasks and background loops as the host `IHostedService`:

```csharp
var host = Host.CreateDefaultBuilder(args)
    .UseServiceProviderFactory(new AutofacServiceProviderFactory())
    .ConfigureContainer<ContainerBuilder>(containerBuilder =>
    {
        containerBuilder.AddLiteBus(liteBus =>
        {
            liteBus.AddMessaging(_ => { });
            liteBus.AddCommands(commands =>
            {
                commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);
            });
        });
    })
    .Build();
```

Without a generic host, resolve `IEnumerable<IHostedService>` from the built container and start the orchestrator yourself, or resolve a manifest service by type and call its contract method directly as the next section shows.

## Run Host Work from the Manifest

Modules register host work through `IModuleConfiguration`, never through host framework types. Core and adapter packages register manifest entries. A host adapter package bridges those entries to the generic host or to a container. `LiteBusHostManifest` is the resolved snapshot after module build. Resolve it from dependency injection to inspect `StartupTasks`, `BackgroundServices`, and `DiagnosticChecks` when you debug composition or assert wiring in a test.

| Contract | Registration | Runs |
| --- | --- | --- |
| `IStartupTask.RunAsync` | `RegisterStartupTask(Type)` | Sequentially before background loops |
| `IBackgroundService.ExecuteAsync` | `RegisterBackgroundService(Type)` | For the life of the host |
| `IDiagnosticCheck.CheckAsync` | `RegisterDiagnosticCheck(Type, name)` | On each probe run |

One-shot startup work implements `IStartupTask`, for example a storage schema initializer. Register storage modules before inbox, outbox, or ingress modules when several startup tasks are present, so schema work appears first in the manifest. Long-running loops implement `IBackgroundService`, for example `InboxProcessorBackgroundService`, `OutboxProcessorBackgroundService`, ingress consumers, and recurring command loops. A probe implements `IDiagnosticCheck` with a stable `Name`, and `Name` must equal the name in its manifest descriptor. The probe runner bounds each probe with a per-probe timeout, so a probe must observe its cancellation token in every awaited operation.

Enable processors and cleanup on the parent builder. `EnableInboxProcessor` registers the inbox processor loop and `EnableOutboxProcessor` registers the outbox processor loop. The inbox or outbox module throws at build time when you enable a processor without a dispatcher on the same builder. `EnableCleanup` on each builder registers its cleanup loop, which deletes terminal rows older than `Retention`. When `Retention` is null, the cleanup loop runs and deletes nothing.

Storage adapters register their schema initializer as an `IStartupTask` when schema creation on startup is enabled, which is the default on the PostgreSQL and SQLite builders. `EnsureAsync` creates missing tables and rejects incompatible shapes without converting them. Call `DisableSchemaInitialization()` on the storage builder when migrations own all DDL, and apply DDL in your deploy path.

Send commands on a loop with `AddRecurring` from `LiteBus.Commands.Recurring` when a command must run on a schedule rather than from a message or a request:

```csharp
liteBus.AddCommands(commands => commands
    .RegisterFromAssembly(typeof(SendDueRemindersCommand).Assembly)
    .AddRecurring(
        () => new SendDueRemindersCommand { BatchSize = 50 },
        host => host.Interval = TimeSpan.FromMinutes(5)));
```

Each pass opens its own dispatch scope and sends one command. When a pass throws, the loop logs the failure and continues after `ErrorBackoff`. The loop runs on every host instance unless the command takes a named lease. Use inbox or outbox processors for work that must be claimed exactly once per message. See [Recurring Commands](../policies/recurring-commands.md) for batch, per-tenant, and schedule forms.

Register handlers with scoped lifetime, which is the default from `RegisterFromAssembly`. Scoped means per mediation, not per request. The dispatch scope is a sibling of the ambient HTTP request scope, so three consequences follow. A scoped `DbContext` in your handler is not the request `DbContext`. Two `SendAsync` calls inside one HTTP request get different scoped instances, so one unit of work cannot span two commands. A service resolved from a test scope is not the instance your handler used. For per-mediation state, take `IExecutionContext` as a constructor dependency and use its `Data` store, which follows the message rather than the surrounding scope. See [Execution Context and Identity](../mediation/execution-context.md).

When you do not use the generic host, resolve an `IStartupTask` and call `RunAsync(cancellationToken)`, or resolve an `IBackgroundService` and call `ExecuteAsync(stoppingToken)`. The call blocks until the work completes or stops, so run a background loop on a task you cancel at shutdown. Probe results map to health endpoints and custom sinks through [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md).

## Compose from Application Modules

An application module is a class that implements `IApplicationModule`. Its `Configure` method receives the same `ILiteBusBuilder` the host composes, and calls the same `AddCommands`, `AddEvents`, `AddOutbox`, and similar extensions. Put the module class in the assembly it configures, next to the handlers and contracts it registers. Each assembly then carries one visible list of what it contributes: the handlers it registers, the durable contracts it names, and the recurring jobs it schedules.

```csharp
public sealed class OrdersModule : IApplicationModule
{
    public void Configure(ILiteBusBuilder liteBus)
    {
        liteBus.AddCommands(commands => commands.RegisterFromAssembly(typeof(OrdersModule).Assembly));
        liteBus.AddOutbox(outbox => outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted"));
    }
}
```

Register one module by type or by instance. The type form constructs the module, so the type needs a parameterless constructor. The instance form suits a module whose configuration needs a value only the host knows:

```csharp
services.AddLiteBus(liteBus =>
{
    liteBus.AddApplicationModule<OrdersModule>();
    liteBus.AddApplicationModule(new PaymentsModule(paymentConnectionString));
});
```

Discover every module in an assembly at once with `AddApplicationModulesFromAssembly(assembly)`. Discovery registers every non-abstract public or internal class that implements `IApplicationModule` and has a parameterless constructor, in type-name order. A nested type passes only when it is nested public or nested internal and every declaring type also passes. Abstract classes, private nested classes, and classes without a parameterless constructor are skipped. Register a class without a parameterless constructor by instance instead. Each registration runs `Configure` against the builder immediately, so every contribution is part of the composition before `AddLiteBus` validates the module graph.

Several application modules configure the same LiteBus modules. Two assemblies both call `AddCommands`, and both register handlers into one command module. Every `Add*` registration extension with a builder checks whether its module is already registered. When it is, the call runs its configuration action on the existing builder instead of registering a second module. Calling `AddCommands` twice therefore configures one module instead of throwing. A child a repeated call declares, such as a storage or dispatch adapter inside a repeated `AddInbox`, joins the same parent module. Registering the same module type twice through `IModuleRegistry.Register` directly still throws `LiteBusConfigurationException` at compose time. The repeated-configure behavior belongs to the `Add*` extensions only.

Two contributions may scan the same assembly while you move scans from the host into modules. The message registry skips a type it already processed, so an overlapping scan registers nothing and throws nothing. Move the scans in a safe order: add a `Configure` method per module that scans its own assembly first, keep the central scans while the per-module scans land, and remove the central scans last. Removing the host scan before the module scans land leaves handlers unregistered.

An application that defines its own contract named `IModule` meets a name collision when a module file adds `using LiteBus.Runtime.Abstractions;` for `IApplicationModule` and `ILiteBusBuilder`. Qualify the application contract in the declaration, or alias one of the two names at the top of the file. Either form keeps both contracts visible in the file.

## Export Telemetry with OpenTelemetry

LiteBus instruments exist whether or not anything listens, and they record nothing until a provider listens. Each OpenTelemetry package registers an activity source, a meter, or both on the `TracerProviderBuilder` and `MeterProviderBuilder` your host already configures. Instrumentation methods extend `TracerProviderBuilder`. Metrics methods extend `MeterProviderBuilder`. Install only the packages for the axes the host composes. A host that composes mediation, inbox, outbox, transport, sagas, and auditing, and publishes through AMQP, wires all seven packages in one `AddOpenTelemetry` call:

| Package | Instrumentation | Metrics |
| --- | --- | --- |
| `LiteBus.Messaging.Extensions.OpenTelemetry` | `AddLiteBusMediationInstrumentation` | `AddLiteBusMediationMetrics` |
| `LiteBus.Inbox.Extensions.OpenTelemetry` | `AddLiteBusInboxInstrumentation` | `AddLiteBusInboxMetrics` |
| `LiteBus.Outbox.Extensions.OpenTelemetry` | `AddLiteBusOutboxInstrumentation` | `AddLiteBusOutboxMetrics` |
| `LiteBus.Transport.Extensions.OpenTelemetry` | `AddLiteBusTransportInstrumentation` | `AddLiteBusTransportMetrics` |
| `LiteBus.Transport.Amqp.Extensions.OpenTelemetry` | None | `AddLiteBusAmqpMetrics` |
| `LiteBus.Saga.Extensions.OpenTelemetry` | `AddLiteBusSagaInstrumentation` | `AddLiteBusSagaMetrics` |
| `LiteBus.Auditing.Extensions.OpenTelemetry` | None | `AddLiteBusAuditingMetrics` |

```csharp
services.AddOpenTelemetry()
    .WithTracing(tracing => tracing
        .AddLiteBusMediationInstrumentation()
        .AddLiteBusInboxInstrumentation()
        .AddLiteBusOutboxInstrumentation()
        .AddLiteBusTransportInstrumentation()
        .AddLiteBusSagaInstrumentation())
    .WithMetrics(metrics => metrics
        .AddLiteBusMediationMetrics()
        .AddLiteBusInboxMetrics()
        .AddLiteBusOutboxMetrics()
        .AddLiteBusTransportMetrics()
        .AddLiteBusAmqpMetrics()
        .AddLiteBusSagaMetrics()
        .AddLiteBusAuditingMetrics());
```

Attach the exporter your host uses, such as a console exporter for local runs or an OTLP exporter for a collector, on the same tracing and metrics builders. Exporter and resource configuration belongs to the host. The LiteBus packages contribute only the sources and meters named in the table.

The AMQP metrics package and the transport metrics package add the same transport meter. AMQP circuit breaker metrics carry the broker tag value `amqp` on that meter, so a host that publishes through AMQP registers `AddLiteBusAmqpMetrics` for the AMQP dimension and keeps `AddLiteBusTransportMetrics` for transport-wide circuit breaker state. The auditing package registers metrics only. Audit trails, checkpoints, and verification emit meters and no activity source.

Per-stage child spans for mediation are opt-in through `MessageModuleBuilder.UseTelemetry`, because mediation volume sits well above durable processing volume. The default mediation instrumentation emits one span per mediation. Probe outcomes and processor state also surface as diagnostics, which [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) covers, including the probe names LiteBus registers.

## Next

- [ASP.NET Core Integration](aspnetcore.md) -- execution identity, idempotency keys, problem details, and management endpoints.
- [Diagnostics, Health Checks, and Telemetry](../operations/diagnostics-and-health.md) -- probe runs, health reporting, and metric export.
- [Recurring Commands](../policies/recurring-commands.md) -- scheduled loops, leases, batches, and per-tenant sweeps.
- [Package and Feature Index](../reference/packages.md) -- the package for each axis, store, broker, and host adapter.
