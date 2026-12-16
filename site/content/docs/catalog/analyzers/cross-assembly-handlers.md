# Cross-Assembly Handlers

## Header

- **ID**: `analyzers.cross-assembly-handler-name`
- **Diagnostic**: `LB1012` (Warning)
- **Maturity**: GA
- **Summary**: Warns when the same handler simple name appears in different assemblies, where assembly scanning can register it ambiguously or twice.

## Trigger Conditions

`LB1012` reports when:

- The analyzer collects handler registrations from source and from eligible referenced assemblies.
- Two or more registrations share the same handler simple name (`HandlerType.Name`).
- Those registrations come from different assemblies.

The warning compares simple names, not full type identity.

This rule is independent of handler coverage across assemblies. LB1008 and LB1009 skip message types whose assembly carries `[assembly: MessageContractsRegisteredIn]` naming another assembly, and the named assembly reports the referenced types it does not handle at the first location of its own compilation. See [Handler Coverage](handler-coverage.md).

## Scope of LB1012

`LB1012` inspects only handler types visible in the analyzed compilation and in the global namespace of referenced assemblies that reference LiteBus. Two shapes of duplicate handler are invisible to it.

First, `internal` and other non-public handlers in a referenced assembly are omitted from the metadata the analyzer walks, because a compilation imports referenced assemblies with public types only unless `InternalsVisibleTo` grants the analyzed assembly access. A reference assembly that strips non-public types omits those handlers the same way. A modular monolith that keeps handlers `internal sealed` and registers them through `RegisterFromAssembly` therefore gets no `LB1012` warning for a handler copied into a second module assembly, even though both copies register at runtime and deliver twice.

Second, sibling module assemblies compile before either one can see the other. Neither compilation contains both copies, and neither references the other assembly, so no single analysis can compare the two simple names. The host compilation that references every module assembly and LiteBus is the first compilation that could see both, and it still cannot see the `internal` copies for the reason above.

Suppressing `LB1012` never addresses either blind spot, because the diagnostic is absent rather than wrong. The runtime validation below covers both shapes, because the message registry at composition holds every registered handler type, `internal` types included.

## Runtime Validation for Internal Handlers

Composition records and, when opted in, rejects the same collision across assemblies. A collision is two or more deduplicated main handlers for one message type that share one simple name (`HandlerType.Name`, compared ordinally), come from distinct assemblies, and include at least two handlers from distinct assemblies without an explicit `[SubscriberName(...)]`. Handlers in different namespaces of one assembly do not collide, however similar their names.

Every host gets visibility without opting in. `MessageModule` records each collision in `LiteBusCompositionSummary.CrossAssemblyHandlerNameCollisions`, naming the message type, the shared simple name, and each colliding handler full type name and assembly name, and the composition summary line renders the collision for the startup log.

Two opt-ins turn the recorded collision into a startup failure with `LiteBusConfigurationException` naming the message, the simple name, and each full handler type and assembly, with the instruction to delete the duplicate handler or disambiguate with `[SubscriberName(...)]`.

- Outbox per-handler delivery: `OutboxModule.ValidateSubscriberNames` runs as composition validation when `EnablePerHandlerDelivery()` is active, so a colliding event handler pair fails composition before any envelope is written per handler.
- Event handlers: `EventModuleBuilder.RequireDistinctHandlerSimpleNames()` registers composition validation in `EventModule` that checks every event descriptor, including POCO events handled through `IEventHandler<TEvent>`.

Disambiguation follows the collision rule. One colliding handler carrying an explicit `[SubscriberName(...)]` leaves fewer than two undisambiguated handlers across distinct assemblies, so the collision clears. Renaming one handler to a module-specific name clears it as well. Deleting the leftover copy is the correct fix when the handler moved modules and the old file stayed behind, because a disambiguated duplicate still runs twice.

## Bad Example

```csharp
// AssemblyA
public sealed class SharedHandlerName : ICommandHandler<CommandA> { ... }

// AssemblyB
public sealed class SharedHandlerName : ICommandHandler<CommandB> { ... }
```

Expected diagnostic:

- `LB1012` for `SharedHandlerName` with both assembly names in the message.

The internal variant reports nothing at build time and is caught at composition instead:

```csharp
// Billing module assembly
internal sealed class OrderPlacedHandler : IEventHandler<OrderPlaced> { ... }

// Shipping module assembly, left behind after the handler moved
internal sealed class OrderPlacedHandler : IEventHandler<OrderPlaced> { ... }
```

## Good Example

```csharp
public sealed class BillingCreateOrderHandler : ICommandHandler<CreateOrderCommand> { ... }
public sealed class FulfillmentCreateShipmentHandler : ICommandHandler<CreateShipmentCommand> { ... }
```

Distinct handler names keep scan-based registration from matching the wrong handler at composition.

## Suppression Guidance

- Prefer unique, domain-specific handler names per assembly.
- If duplicate names are intentional, avoid broad assembly scanning or isolate registration scopes.
- Suppress only when registration paths are deterministic and reviewed.
- Do not rely on a suppression, or on the absence of `LB1012`, for `internal` handlers or for handlers in sibling assemblies that do not reference each other. Check `LiteBusCompositionSummary.CrossAssemblyHandlerNameCollisions`, or opt in to `EnablePerHandlerDelivery()` or `RequireDistinctHandlerSimpleNames()` to fail startup on the collision.

## Packages

- `LiteBus.Analyzers` (`LB1012`)
- `LiteBus.Outbox` (per-handler delivery validation)
- `LiteBus.Events` (`RequireDistinctHandlerSimpleNames`)
- `LiteBus.Messaging` (`LiteBusCompositionSummary.CrossAssemblyHandlerNameCollisions`)

## Test Coverage

Source: `tests/LiteBus.Analyzers.UnitTests/DuplicateHandlerAcrossAssembliesAnalyzerTests.cs`

| Test method | Verifies |
| --- | --- |
| `DuplicateHandlerAcrossAssemblies_ShouldReportWhenNameExistsInTwoAssemblies` | Duplicate command handler name across two assemblies reports `LB1012` |
| `DuplicateHandlerNameInSameAssembly_ShouldNotReport` | Name differences in same assembly do not report |
| `DuplicateEventHandlerAcrossAssemblies_ShouldReportWhenNameExistsInTwoAssemblies` | Duplicate event handler name across two assemblies reports `LB1012` |

Runtime validation tests:

| Test method | Project | Verifies |
| --- | --- | --- |
| `EnablePerHandlerDelivery_CrossAssemblyInternalHandlersWithSameSimpleName_ShouldThrow` | `LiteBus.Outbox.UnitTests` | Two `internal` handlers from distinct assemblies sharing a simple name fail per-handler outbox composition |
| `EnablePerHandlerDelivery_CrossAssemblyInternalHandlersDisambiguatedBySubscriberName_ShouldSucceed` | `LiteBus.Outbox.UnitTests` | An explicit `[SubscriberName(...)]` on one handler satisfies per-handler validation |
| `EnablePerHandlerDelivery_SameAssemblyDifferentNamespaceHandlersWithSameSimpleName_ShouldSucceed` | `LiteBus.Outbox.UnitTests` | Same simple name inside one assembly does not collide |
| `WithoutPerHandlerDelivery_CrossAssemblyInternalHandlersWithSameSimpleName_ShouldRecordInCompositionSummary` | `LiteBus.Outbox.UnitTests` | Collisions reach `LiteBusCompositionSummary.CrossAssemblyHandlerNameCollisions` without per-handler delivery |
| `RequireDistinctHandlerSimpleNames_CrossAssemblyInternalHandlersWithSameSimpleName_ShouldThrow` | `LiteBus.Mediator.UnitTests` | Opted-in event validation fails composition on a cross-assembly simple-name collision |
| `RequireDistinctHandlerSimpleNames_CrossAssemblyInternalHandlersForPocoEvent_ShouldThrow` | `LiteBus.Mediator.UnitTests` | Opted-in event validation also covers POCO events |
| `RequireDistinctHandlerSimpleNames_DisambiguatedWithSubscriberName_ShouldSucceedAndReportNoCollision` | `LiteBus.Mediator.UnitTests` | `[SubscriberName(...)]` satisfies event validation and clears the summary collision |
| `RequireDistinctHandlerSimpleNames_SameAssemblyDifferentNamespaces_ShouldSucceed` | `LiteBus.Mediator.UnitTests` | Same simple name inside one assembly does not collide |
| `DefaultEventModule_CrossAssemblyInternalHandlersWithSameSimpleName_ShouldRecordInSummary` | `LiteBus.Mediator.UnitTests` | Collisions reach the composition summary without the opt-in |

## References

- [Handler Coverage](handler-coverage.md)
- [Subscriber Names](subscriber-names.md)
- [Troubleshooting](../../operations/troubleshooting.md)
