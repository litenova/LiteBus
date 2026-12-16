# Runtime

This page is a contributor contract reference. If you use LiteBus, start with [the documentation overview](../../index.md).

The LiteBus runtime holds the compose-time module graph and the in-process messaging engine that the mediator, durable, transport, and hosting layers build on. The runtime and messaging layers stay container-neutral and host-neutral.

## Axis Scope

- Module composition contracts (`IModule`, `IModuleRegistry`, `IModuleConfiguration`)
- Dependency registration abstraction (`IDependencyRegistry`)
- Shared messaging foundations (`MessageModule`, message and contract registries)
- Core mediation engine (descriptor resolution, strategy execution, scoped dispatch)
- Durable metadata mapping and payload handling primitives (serialization, trace metadata, payload encryption hook)

## Packages

| Package | Dependency role | Purpose |
| --- | --- | --- |
| `LiteBus.Runtime.Abstractions` | Platform contracts | Contracts for modules, registries, dependencies, dispatch scopes, and runtime exceptions |
| `LiteBus.Runtime` | Core implementation | Default module registry, module configuration, dependency registry, and advanced builder |
| `LiteBus.Messaging.Abstractions` | Mediation contracts | Messaging contracts, descriptors, and mediation requests |
| `LiteBus.Messaging` | Core implementation | Message module, mediator engine, registries, serializer, and metadata mapper |
| `LiteBus.Runtime.Extensions.Microsoft.DependencyInjection` | Host adapter | Microsoft DI dispatch scopes and host bridging |
| `LiteBus.Runtime.Extensions.Autofac` | Host adapter | Autofac dispatch scopes |
| `LiteBus.Runtime.Extensions.Hosting` | Host adapter | Generic host bridging for background services |
| `LiteBus.Runtime.Extensions.Microsoft.Hosting` | Host adapter | Microsoft generic host bridging |
| `LiteBus.Runtime.Extensions.Autofac.Hosting` | Host adapter | Autofac generic host bridging |
| `LiteBus.Messaging.Extensions.OpenTelemetry` | Host adapter | Mediation telemetry registration |
| `LiteBus.DurableMessaging.Abstractions` | Durable contracts | Durable metadata mapping and payload handling contracts |

## Capabilities (19)

| ID | Name | Maturity | Package(s) |
| --- | --- | --- | --- |
| [runtime.modules](modules.md) | Module contract | GA | `LiteBus.Runtime.Abstractions` |
| [runtime.module-registry](module-registry.md) | Module registry and build order | GA | `LiteBus.Runtime`, `LiteBus.Runtime.Abstractions` |
| [runtime.module-dependencies](module-dependencies.md) | Module dependency ordering | GA | `LiteBus.Runtime`, `LiteBus.Runtime.Abstractions` |
| [runtime.module-configuration](module-configuration.md) | Module configuration and shared context | GA | `LiteBus.Runtime`, `LiteBus.Runtime.Abstractions` |
| [runtime.composite-modules](composite-modules.md) | Composite parent and child modules | GA | `LiteBus.Runtime`, `LiteBus.Runtime.Abstractions` |
| [runtime.litebus-builder](litebus-builder.md) | Composition builder surface | GA | `LiteBus.Runtime.Abstractions`, `LiteBus.Runtime` |
| [runtime.dependency-registry](dependency-registry.md) | Container-neutral dependency registry | GA | `LiteBus.Runtime`, `LiteBus.Runtime.Abstractions` |
| [runtime.message-module](message-module.md) | Foundational messaging module | GA | `LiteBus.Messaging` |
| [runtime.message-registry](message-registry.md) | Message and handler type registry | GA | `LiteBus.Messaging`, `LiteBus.Messaging.Abstractions` |
| [runtime.contract-registry](contract-registry.md) | Message contract registry | GA | `LiteBus.Messaging`, `LiteBus.Messaging.Abstractions` |
| [runtime.message-mediator](message-mediator.md) | Core message mediator | GA | `LiteBus.Messaging`, `LiteBus.Messaging.Abstractions` |
| [runtime.mediation-strategies](mediation-strategies.md) | Pluggable mediation strategies | GA | `LiteBus.Messaging`, `LiteBus.Messaging.Abstractions` |
| [runtime.handler-descriptors](handler-descriptors.md) | Handler descriptor model | GA | `LiteBus.Messaging.Abstractions` |
| [runtime.message-resolution](message-resolution.md) | Message resolve strategies | GA | `LiteBus.Messaging`, `LiteBus.Messaging.Abstractions` |
| [runtime.dispatch-scopes](dispatch-scopes.md) | Per-mediation DI scopes | GA | `LiteBus.Runtime.Abstractions`, `LiteBus.Runtime`, `LiteBus.Runtime.Extensions.Microsoft.DependencyInjection`, `LiteBus.Runtime.Extensions.Autofac`, `LiteBus.Messaging` |
| [runtime.message-serialization](message-serialization.md) | Message serialization | GA | `LiteBus.Messaging`, `LiteBus.Messaging.Abstractions` |
| [runtime.payload-protection](payload-protection.md) | Payload encryption hook | GA | `LiteBus.Messaging`, `LiteBus.Messaging.Abstractions` |
| [runtime.trace-metadata](trace-metadata.md) | Trace metadata and propagation | GA | `LiteBus.Messaging.Abstractions`, `LiteBus.Messaging` |
| [runtime.composition-model](composition-model.md) | Composition model | GA | `LiteBus.Messaging`, `LiteBus.Messaging.Abstractions` |

## Runtime and Messaging Flow

```text
AddLiteBus(...)
  -> modules register in IModuleRegistry
  -> BuildOrder() computes topological order and freezes registry
  -> each module Build(IModuleConfiguration) runs in order
  -> MessageModule creates IMessageRegistry and IMessageContractRegistry contexts
  -> mediator resolves message descriptor and handlers from scoped provider
  -> strategy executes pre/main/post/error/completion pipeline
```

## Test Sources

| Area | Primary test projects |
| --- | --- |
| Module contracts, registry ordering, dependency registry, builder, module configuration | `LiteBus.Runtime.UnitTests` |
| Messaging registry, mediator behavior, resolution strategy, open generics, context propagation | `LiteBus.Mediator.UnitTests` |

## Cross-Axis Links

- Runtime module ordering in this axis: [runtime.module-registry](module-registry.md)
- Architecture context: [Architecture](../../architecture/README.md)
- Extensibility guidance: [Extending](../../extending/README.md)
