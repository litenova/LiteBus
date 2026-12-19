# Analyzers

`LiteBus.Analyzers` provides compile-time rules for handler coverage, handler uniqueness, durable contract registration, inbox acceptance shape, transactional configuration wiring, required declarations, shortcut and handler-priority shape, command handler discipline, subscriber naming, definition concerns, idempotency replay results, and domain event decisions. The package has no runtime dependency, so application projects and test projects can both reference it.

This page is the contributor contract reference for the rule inventory. Readers using LiteBus start with [the documentation overview](../../index.md).

```xml
<PackageReference Include="LiteBus.Analyzers" PrivateAssets="all" />
```

## Capability Index

| ID | Name | Maturity |
| --- | --- | --- |
| [analyzers.missing-command-handler](handler-coverage.md) | Missing command handler | GA |
| [analyzers.missing-query-handler](handler-coverage.md) | Missing query or stream query handler | GA |
| [analyzers.duplicate-command-handler](handler-duplicates.md) | Duplicate command handler | GA |
| [analyzers.duplicate-query-handler](handler-duplicates.md) | Duplicate query or stream query handler | GA |
| [analyzers.cross-assembly-handler-name](cross-assembly-handlers.md) | Cross-assembly handler name collision | GA |
| [analyzers.missing-contract-on-handled-type](contract-registration.md) | Handled durable type missing contract registration | GA |
| [analyzers.explicit-contract-registration](contract-registration.md) | Attributed durable type missing explicit registration | GA |
| [analyzers.inbox-result-command-guard](inbox-accept-rules.md) | Result command passed to inbox accept APIs | GA |
| [analyzers.orphan-handler-tag](handler-tags.md) | Handler tag not referenced by mediation routing | GA |
| [analyzers.query-handler-purity](query-handler-purity.md) | Query handler depends on side-effecting API | GA |
| [analyzers.open-generic-handler-shape](open-generic-handlers.md) | Unsupported open generic handler shape | GA |
| [analyzers.processor-dispatcher-coupling](processor-dispatcher-coupling.md) | Processor enabled without dispatcher registration | GA |
| [analyzers.transactional-ef-interceptor](transactional-ef-interceptor.md) | Transactional EF storage missing save interceptor | GA |
| [analyzers.transactional-inbox-dbcontext](transactional-inbox-wiring.md) | Transactional inbox store injected without DbContext | GA |
| [analyzers.transactional-outbox-dbcontext](transactional-outbox-wiring.md) | Transactional outbox store injected without DbContext | GA |
| [analyzers.missing-audit-declaration](audit-declaration.md) | Command or query states no audit position | GA |
| [analyzers.untyped-shortcut-on-result-message](shortcut-contracts.md) | Untyped shortcut on a message that produces a result | GA |
| [analyzers.missing-idempotency-replay-result](idempotency-replay-result.md) | Keyed idempotency declaration for a result command omits ReplayResult | GA |
| [analyzers.missing-declaration](required-declarations.md) | Command or query states no position on a required declaration | GA |
| [analyzers.reserved-handler-priority](reserved-handler-priority.md) | Handler priority inside the reserved range | GA |
| [analyzers.nested-mediation-in-command-handler](nested-mediation-in-command-handler.md) | Command handler mediates another message inside its handle method | GA |
| [analyzers.external-side-effect-in-command-handler](external-side-effect-in-command-handler.md) | Command handler injects an external side-effect type | GA |
| [analyzers.non-transactional-outbox-in-command-handler](transactional-outbox-wiring.md) | Command handler injects the non-transactional outbox | GA |
| [analyzers.transactional-outbox-context-not-configured](transactional-outbox-wiring.md) | Transactional outbox context not configured | GA |
| [analyzers.subscriber-name-reused](subscriber-names.md) | Subscriber name reused for different message types | GA |
| [analyzers.definition-mixes-concerns](definition-concerns.md) | Definition class mixes concerns | GA |
| [analyzers.unattributed-contract-in-registered-assembly](contract-registration.md) | Unattributed contract in registered assembly | GA |
| [analyzers.contract-registration-mismatch](contract-registration.md) | Contract registration disagrees with [MessageContract] | GA |
| [analyzers.domain-event-decision](domain-event-decisions.md) | Domain event states no outbox decision | GA |
| [analyzers.context-loading](context-loading.md) | Missing or duplicate context loader for requested context | GA |
| [analyzers.service-locator-mediator](service-locator-mediator.md) | Avoid service locator resolution of LiteBus mediators | GA |

## Diagnostic Inventory (LB1001-LB1035)

| ID | Severity | Category | Rule | Capability page |
| --- | --- | --- | --- | --- |
| `LB1001` | Error | `LiteBus.Handlers` | Duplicate `ICommandHandler<TCommand>` registrations for one command type | [handler-duplicates.md](handler-duplicates.md) |
| `LB1002` | Reserved | N/A | Reserved, never shipped | N/A |
| `LB1003` | Warning | `LiteBus.Handlers` | Query or stream query handler depends on side-effecting APIs | [query-handler-purity.md](query-handler-purity.md) |
| `LB1004` | Error | `LiteBus.Inbox` | `ICommand<TResult>` accepted into inbox APIs | [inbox-accept-rules.md](inbox-accept-rules.md) |
| `LB1005` | Error | `LiteBus.Handlers` | Open generic handler exposes unsupported type-parameter count | [open-generic-handlers.md](open-generic-handlers.md) |
| `LB1006` | Reserved | N/A | Reserved, never shipped | N/A |
| `LB1007` | Warning | `LiteBus.Contracts` | Handled durable command or event has no contract attribute or registration | [contract-registration.md](contract-registration.md) |
| `LB1008` | Error | `LiteBus.Handlers` | Command type has no main command handler | [handler-coverage.md](handler-coverage.md) |
| `LB1009` | Error | `LiteBus.Handlers` | Query or stream query type has no main handler | [handler-coverage.md](handler-coverage.md) |
| `LB1010` | Error | `LiteBus.Handlers` | Duplicate query or stream query handlers for one query type | [handler-duplicates.md](handler-duplicates.md) |
| `LB1011` | Warning | `LiteBus.Handlers` | Handler tag is not referenced by any mediation tag filter | [handler-tags.md](handler-tags.md) |
| `LB1012` | Warning | `LiteBus.Handlers` | Handler simple name appears in more than one assembly | [cross-assembly-handlers.md](cross-assembly-handlers.md) |
| `LB1013` | Warning | `LiteBus.Outbox` | Constructor injects `ITransactionalOutboxStore` without `DbContext` | [transactional-outbox-wiring.md](transactional-outbox-wiring.md) |
| `LB1014` | Error | `LiteBus.Configuration` | Inbox or outbox processor enabled without dispatcher in same scope | [processor-dispatcher-coupling.md](processor-dispatcher-coupling.md) |
| `LB1015` | Warning | `LiteBus.Configuration` | Transactional EF storage enforces setup without save interceptor | [transactional-ef-interceptor.md](transactional-ef-interceptor.md) |
| `LB1016` | Warning | `LiteBus.Inbox` | Constructor injects `ITransactionalInboxStore` without `DbContext` | [transactional-inbox-wiring.md](transactional-inbox-wiring.md) |
| `LB1017` | Warning | `LiteBus.Contracts` | `[MessageContract]` type has no explicit `Register` or `RegisterFromAssembly` | [contract-registration.md](contract-registration.md) |
| `LB1018` | Warning (off by default) | `LiteBus.Auditing` | Command or query type states no audit position | [audit-declaration.md](audit-declaration.md) |
| `LB1019` | Warning | `LiteBus.Handlers` | Shortcut uses the untyped contract for a message that produces a result | [shortcut-contracts.md](shortcut-contracts.md) |
| `LB1020` | Warning (off by default) | `LiteBus.Declarations` | Command or query type states no position on a configured declaration | [required-declarations.md](required-declarations.md) |
| `LB1021` | Warning | `LiteBus.Declarations` | `litebus_required_declarations` names a type that does not resolve | [required-declarations.md](required-declarations.md) |
| `LB1022` | Warning | `LiteBus.Handlers` | `[HandlerPriority]` value falls inside the range LiteBus reserves for its own handlers | [reserved-handler-priority.md](reserved-handler-priority.md) |
| `LB1023` | Warning (reports only when `litebus_forbid_nested_commands` is `true`) | `LiteBus.Handlers` | Command handler sends or publishes another message inside its handle method | [nested-mediation-in-command-handler.md](nested-mediation-in-command-handler.md) |
| `LB1024` | Warning (off by default) | `LiteBus.Handlers` | Command handler injects an external side-effect type through its constructor | [external-side-effect-in-command-handler.md](external-side-effect-in-command-handler.md) |
| `LB1025` | Warning | `LiteBus.Outbox` | `IOutbox` injected in a command handler in a compilation that configures the transactional outbox | [transactional-outbox-wiring.md](transactional-outbox-wiring.md) |
| `LB1026` | Warning | `LiteBus.Outbox` | `ITransactionalOutbox<TContext>` injected for a context no `UseDbContext<TContext>()` call configures | [transactional-outbox-wiring.md](transactional-outbox-wiring.md) |
| `LB1027` | Warning | `LiteBus.Outbox` | One subscriber name shared by handlers of different message types | [subscriber-names.md](subscriber-names.md) |
| `LB1028` | Info | `LiteBus.Declarations` | One definition class declares more than one declaration concern | [definition-concerns.md](definition-concerns.md) |
| `LB1029` | Warning | `LiteBus.Contracts` | Durable type without `[MessageContract]` in an assembly that names a registering assembly | [contract-registration.md](contract-registration.md) |
| `LB1030` | Warning | `LiteBus.Contracts` | Explicit registration name or version disagrees with `[MessageContract]` | [contract-registration.md](contract-registration.md) |
| `LB1031` | Warning | `LiteBus.Outbox` | Domain event type states no outbox decision while required decisions are on | [domain-event-decisions.md](domain-event-decisions.md) |
| `LB1032` | Warning | `LiteBus.Handlers` | Keyed idempotency declaration for a result command omits `ReplayResult = true` | [idempotency-replay-result.md](idempotency-replay-result.md) |
| `LB1033` | Warning | `LiteBus.Handlers` | Handler or enriched projection requests `TContext` with no matching context loader | [context-loading.md](context-loading.md) |
| `LB1034` | Warning | `LiteBus.Handlers` | Multiple context loaders match the same `(TMessage, TContext)` pair | [context-loading.md](context-loading.md) |
| `LB1035` | Warning | `LiteBus.Handlers` | Handler or application service resolves a LiteBus mediator from `IServiceProvider` | [service-locator-mediator.md](service-locator-mediator.md) |

## Suppression Policy

- Prefer fixing the code path that triggers the diagnostic.
- Suppress only for intentional deviations that have explicit code review approval.
- Keep suppression scope narrow (`#pragma warning disable <ID>` around one block, then restore).

## References

- [Analyzers.md](../../reference/analyzers.md)
- [Capability-Catalog.md](../../reference/capability-catalog.md)
