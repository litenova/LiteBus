# Composition Model

- **ID**: `runtime.composition-model`
- **Name**: Composition model
- **Maturity**: GA
- **Summary**: Gives composition checks a read-only view of every message, declaration, policy, contract, port, and contributed section the host composed, plus a deterministic JSON export.

## What It Does

`ICompositionModel` is the read-only view of everything the host composed. `MessageModuleBuilder.ValidateComposition(Action<ICompositionModel>)` registers a check that runs after every module has built, so the model holds the complete composition. Throw from the callback to fail composition. A check that names every offender in one message lets a team fix a convention in one pass instead of one restart at a time.

Applications use the model to enforce their own conventions. Hosts log the exported JSON at startup. CI diffs the JSON between builds as a compliance record. The model reports the resolved implementation of every port as default or replaced, so a diff shows which port a host replaced and which format or policy it runs. Nothing in the model changes runtime behavior. It only makes composition readable.

## Public Surface

| API | Role |
| --- | --- |
| `MessageModuleBuilder.ValidateComposition(Action<ICompositionModel>)` | Registers a composition check that receives the model after every module has built. Throwing fails composition |
| `ICompositionModel.Messages` | The message catalog: every registered message and what it declares |
| `ICompositionModel.DeclarationsFor(Type)` | Declaration provenance records for one message, one record per effective declaration value in ordinal declaration type name order. An unknown message or a message that declares nothing returns an empty list |
| `ICompositionModel.DeclaredPolicyNames` | Policy names messages declare, in ordinal order |
| `ICompositionModel.RegisteredPolicyNames` | Policy names the composition registered, in ordinal order |
| `ICompositionModel.Contracts` | Contract registrations the composition holds, in ordinal contract name, then version, order |
| `ICompositionModel.Ports` | The resolved implementation of every port, marked default or replaced, in ordinal port type name order |
| `ICompositionModel.Handlers` | Every handler linked to a registered message, with its stage, assembly, subscriber name, delivery, and priority. The default implementation returns none for a model that does not describe handlers |
| `ICompositionModel.Sections` | Sections features contributed to the composition, in ordinal section name order |
| `ICompositionModel.ToJson()` | Deterministic JSON export for CI diffs and compliance records. Byte-identical across runs for the same composition |

```csharp
messaging.ValidateComposition(model =>
{
    var unknown = model.DeclaredPolicyNames.Except(model.RegisteredPolicyNames).ToList();
    if (unknown.Count > 0)
    {
        throw new InvalidOperationException($"Unregistered policies: {string.Join(", ", unknown)}");
    }
});
```

## Packages

- `LiteBus.Messaging.Abstractions` for `ICompositionModel` and the entry and section types
- `LiteBus.Messaging` for the model implementation and `ValidateComposition`

## Requires

- `runtime.message-module`
- `runtime.message-registry`
- `runtime.contract-registry`

## Invariants

- The model handed to a validation callback holds every message, declaration, policy, contract, port, and contributed section the host composed, because it runs after every module has built.
- `ToJson()` carries a `schemaVersion` field, the messages with their per-message declaration source tables, the declared and registered policy names, the contracts, the resolved ports, and every contributed section. Keys sort ordinally at every level, so the output is byte-identical across runs and process restarts for the same composition.
- A port entry names whether the resolved implementation is the framework default or an application replacement.
- Two sections with the same name fail composition. The same section source registered twice registers once.
- Reading the model changes no runtime behavior.

## Non-Goals

- Changing composed behavior from a check. Checks observe and fail composition. They do not reconfigure it.
- A mutable registry. `Replace` on the owning builders is the deliberate override path for a recorded value.

## Observability

The model emits no telemetry. Hosts that log `ToJson()` at startup make the composition visible in application logs, and CI diffs of the JSON make port replacements and declaration changes reviewable.

## Test Coverage

### Covered

| Test method | Project |
| --- | --- |
| `ValidateComposition_receives_model_with_message_catalog` | `LiteBus.Mediator.UnitTests` |
| `DeclarationsFor_reports_definition_source` | `LiteBus.Mediator.UnitTests` |
| `DeclarationsFor_reports_attribute_source` | `LiteBus.Mediator.UnitTests` |
| `DeclarationsFor_reports_default_source` | `LiteBus.Mediator.UnitTests` |
| `DeclarationsFor_reports_convention_source` | `LiteBus.Mediator.UnitTests` |
| `DeclarationsFor_expands_exemptions` | `LiteBus.Mediator.UnitTests` |
| `DeclarationsFor_returns_empty_for_unknown_message` | `LiteBus.Mediator.UnitTests` |
| `Declared_and_registered_policy_names_are_visible` | `LiteBus.Mediator.UnitTests` |
| `Unknown_policy_names_fail_composition_through_the_model` | `LiteBus.Mediator.UnitTests` |
| `Contracts_list_registrations_with_owning_assemblies` | `LiteBus.Mediator.UnitTests` |
| `Ports_report_framework_defaults` | `LiteBus.Mediator.UnitTests` |
| `Ports_report_application_replacements` | `LiteBus.Mediator.UnitTests` |
| `Sections_collect_sources` | `LiteBus.Mediator.UnitTests` |
| `Duplicate_section_name_fails_composition` | `LiteBus.Mediator.UnitTests` |
| `ToJson_carries_schema_version` | `LiteBus.Mediator.UnitTests` |
| `ToJson_orders_keys_ordinally` | `LiteBus.Mediator.UnitTests` |
| `ToJson_is_byte_identical_across_builds` | `LiteBus.Mediator.UnitTests` |
| `ToJson_carries_declarations_policies_contracts_ports_sections` | `LiteBus.Mediator.UnitTests` |

### Untested

- Very large compositions in the JSON export. Ordering and content are covered at representative sizes.

### Out-of-Scope

- Writing the model back into a composition.

## References

- [Message module](message-module.md)
- [Message serialization](message-serialization.md)
