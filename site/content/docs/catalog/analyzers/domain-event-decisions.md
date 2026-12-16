# Domain Event Decisions

## Header

- **ID**: `analyzers.domain-event-decision`
- **Diagnostic**: `LB1031` (Warning)
- **Maturity**: GA
- **Summary**: Reports concrete domain event types that state no outbox decision while required domain event decisions are on.

## Purpose

A collected domain event is staged at commit time, so an event with no outbox decision either vanishes or fails the commit under `RequireDomainEventDecision`. This rule reports the event type at build time, while the decision can still be added beside it.

## Trigger Conditions

`LB1031` reports a concrete `IEvent` type when every condition below holds:

- Required decisions are on for the compilation, as described under Enabling the Rule.
- The type states no explicit decision: no `IgnoreDomainEvent`, `TranslateDomainEvent`, `StageDomainEvent`, or `PublishDomainEventInProcess` call names the type.
- No `IDomainEventTranslator` implementation in the compilation translates the type.
- No `IEventHandler` or `IProjection` implementation in the compilation subscribes to the type. A handler or a projection counts as a subscription without checking its registration call.

Plain-object events with no `IEvent` marker are outside this rule. The runtime staging handler still throws for them before the commit when required decisions are on.

## Enabling the Rule

Reporting is decided in this order:

1. The `litebus_require_domain_event_decision` value for the syntax tree, when the `.editorconfig` key is present for that tree.
2. The global `litebus_require_domain_event_decision` value.
3. A `RequireDomainEventDecision()` call on the outbox module builder in the same compilation.

```ini
# .editorconfig
[*.cs]
litebus_require_domain_event_decision = true
```

Set the key in a domain assembly whose composition root, and its `RequireDomainEventDecision()` call, live in another assembly. When the key is absent everywhere, the composition call decides.

## Bad Example

```csharp
using LiteBus.Events.Abstractions;

public sealed record OrderPlaced(Guid OrderId) : IEvent;
```

Expected diagnostic:

- `LB1031` while required decisions are on, because the event states no outbox decision and no handler, projection, or translator subscribes to it.

## Good Examples

State an explicit decision on the outbox module builder:

```csharp
using LiteBus.Events.Abstractions;
using LiteBus.Outbox.Abstractions;

public static class OutboxConfiguration
{
    public static void Configure(OutboxModuleBuilder outbox)
    {
        outbox.IgnoreDomainEvent<OrderPlaced>();
    }
}
```

Subscribe a handler or a projection for the event. That subscription is the decision the rule accepts, so no explicit call is needed for the type.

## Suppression Guidance

- State a decision for the event instead of suppressing. Each event needs exactly one outbox decision.
- Suppress only for a type the runtime never stages, and document why it cannot be collected.

## Test Coverage

Source: `tests/LiteBus.Analyzers.UnitTests/UndecidedDomainEventAnalyzerTests.cs`

| Test method | Verifies |
| --- | --- |
| `BareEventWhileRequired_ProducesDiagnostic` | A bare event reports while required decisions are on |
| `BareEventWhileNotRequired_ProducesNoDiagnostic` | A bare event stays silent while required decisions are off |
| `EventWithHandler_ProducesNoDiagnostic` | An event handler subscription silences the rule |
| `EventWithProjection_ProducesNoDiagnostic` | A projection subscription silences the rule |
| `EventWithTranslator_ProducesNoDiagnostic` | A translator implementation silences the rule |
| `TranslatedEvent_ProducesNoDiagnostic` | `TranslateDomainEvent` silences the rule |
| `IgnoredEvent_ProducesNoDiagnostic` | `IgnoreDomainEvent` silences the rule |
| `StagedEvent_ProducesNoDiagnostic` | `StageDomainEvent` silences the rule |
| `PublishedInProcessEvent_ProducesNoDiagnostic` | `PublishDomainEventInProcess` silences the rule |
| `NonEventType_ProducesNoDiagnostic` | Non-event types are never reported |
| `AbstractEvent_ProducesNoDiagnostic` | Abstract event types are never reported |
| `BareEventWithEditorConfigOptIn_ProducesDiagnostic` | A bare event reports through the global `.editorconfig` opt-in |
| `BareEventWithPerTreeEditorConfigOptIn_ProducesDiagnostic` | A bare event reports through a per-file `.editorconfig` opt-in |
| `BareEventWithEditorConfigOptOut_ProducesNoDiagnostic` | A bare event stays silent through the `.editorconfig` opt-out |
| `BareEventWithRequireCallButEditorConfigDisabled_ProducesNoDiagnostic` | An `.editorconfig` opt-out decides ahead of the composition call |

## References

- [Analyzers](../../reference/analyzers.md)
- [Domain events and unit of work](../durable-core/domain-events-unit-of-work.md)
