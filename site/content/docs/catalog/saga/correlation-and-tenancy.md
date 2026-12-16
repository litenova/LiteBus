# Correlation and Tenancy

- **ID**: `saga.correlation-and-tenancy`
- **Name**: Correlation and Tenancy
- **Maturity**: Extension
- **Summary**: A saga instance is keyed by the saga definition id, the correlation id, and the optional tenant id, where the correlation id comes from a business key or from durable trace metadata.

## What It Does

`SagaCorrelation` identifies one saga instance in storage. It carries `CorrelationId`, `SagaDefinitionId`, and an optional `TenantId`. `SagaDefinitionId` comes from state registration. When tenant metadata is present on the durable message, `TenantId` comes from that metadata and participates in the storage key.

LiteBus resolves the correlation id in one of two ways:

- **Business key.** `StartsWith<TMessage>(sagaDefinitionId, selector)` and `ContinuesWith<TMessage>(sagaDefinitionId, selector)` register a selector that reads the key from the message body. A starter creates the instance when no row exists and continues it when one does, so two envelopes with different trace correlation identifiers converge on one saga row. A continuer with no row suppresses dispatch and is logged at debug level, so the handler does not run.
- **Envelope correlation.** A contract with no business-key registration keeps the durable trace correlation. The hook reads `IProcessorEnvelope.CorrelationId`, which comes from `MessageTrace.Correlated`, `MessageTrace.Workflow`, or `MessageTrace.Distributed` on the accepted or enqueued item.

`SagaProcessorHook` builds the correlation from `IProcessorEnvelope` and the state registry mappings. If neither source yields a key and no business-key registration exists, the hook does nothing and dispatch continues without an active `ISagaContext`. When a business-key selector returns an empty or whitespace key, or a continuer has no instance, the hook suppresses dispatch (logged at warning level for a blank key and at debug level for a missing continuer instance), so the handler does not run.

## Public Surface

| Surface | Package | Role |
| --- | --- | --- |
| `SagaCorrelation` | `LiteBus.Saga.Abstractions` | Correlation value object (`CorrelationId`, `SagaDefinitionId`, `TenantId`) |
| `SagaModuleBuilder.StartsWith<TMessage>(...)` | `LiteBus.Saga` | Registers a business key that may create the instance |
| `SagaModuleBuilder.ContinuesWith<TMessage>(...)` | `LiteBus.Saga` | Registers a business key that applies only to an existing instance |
| `InboxAcceptMetadata.Trace` | `LiteBus.Inbox.Abstractions` | Entry point for correlated trace (`MessageTrace.Correlated(...)`) |
| `InboxAcceptMetadata.Tenant` | `LiteBus.Inbox.Abstractions` | Optional tenant scope that becomes part of the saga storage key |
| `OutboxEnqueueMetadata.Trace` | `LiteBus.Outbox.Abstractions` | Correlated trace for an enqueued outbox event |
| `OutboxEnqueueMetadata.Tenant` | `LiteBus.Outbox.Abstractions` | Optional tenant scope for an outbox event saga |

## Packages

- `LiteBus.Saga.Abstractions`
- `LiteBus.Saga`

## Requires

- The durable message carries either a business-key registration or correlated trace metadata, so the dispatch participates in a saga.
- `saga.state-registration`, which resolves definition ids.

## Invariants

- A starter creates the row under its business key when no row exists and continues the row when one does.
- A continuer with no row suppresses dispatch, logged at debug level, instead of creating a row or running the handler without a scope.
- When the business-key selector returns an empty or whitespace key, the hook suppresses dispatch and logs at warning level; the handler does not run.
- When the correlation id is empty or whitespace and no business-key registration exists, the hook does nothing for that dispatch and creates no saga scope.
- Related messages must carry the same tenant id to target one row.
- A completed saga row does not reactivate the handler context for mutation.
- `StartsWith` and `ContinuesWith` register one definition per message type. A conflicting repeat fails composition with `DurableStorageConfigurationException`.

## Non-Goals

- The saga does not generate correlation ids automatically.
- The saga key does not enforce a causation chain.
- Unless tenant metadata is supplied, the saga provides no tenant isolation.
- The saga does not merge instances across tenants.

## Observability

Correlation construction has no dedicated observability.

Use the following instead:

- Log durable accepts and enqueues with their correlation and tenant ids at the application edge.
- Use tenant-scoped inbox or outbox metrics when tenant isolation is enabled on storage (durable-core axis).
- For support tooling, query the store with `QueryAsync` filtered by `CorrelationId` or `TenantId`.

## References

- [Architecture](../../architecture/README.md)
- [Roadmap](../../roadmap/README.md)
- [store](store.md)
- [state-registration](state-registration.md)

## Test Coverage

### Covered Use Cases

#### `SagaBusinessKeyCorrelationTests.BeforeDispatchAsync_WhenStarterCarriesBusinessKey_CreatesOneInstanceForDifferentTraceIds`

- **Use case**: A starting message creates one saga instance keyed by the business key rather than the trace id.
- **Test kind**: Unit
- **Description**: Two dispatches carry different trace correlation identifiers but the same business key.
- **Behavior**: The starter selector derives the correlation id from the message body.
- **Expected outcome**: One instance exists under the business key, and the second dispatch continues it.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaBusinessKeyCorrelationTests.BeforeDispatchAsync_WhenContinuerHasNoInstance_SkipsDispatch`

- **Use case**: A continuing message with no saga instance does not create one.
- **Test kind**: Unit
- **Description**: A continuer runs before any starter message.
- **Behavior**: The hook finds no instance, suppresses dispatch, and logs at debug level.
- **Expected outcome**: Dispatch is suppressed, the handler does not run, and no row is created.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `SagaProcessorHookTests.ProcessPendingAsync_PersistsSagaStateAfterSuccessfulDispatch`

- **Use case**: A correlated accept applies handler mutations to one saga instance keyed by the correlation id.
- **Test kind**: Unit
- **Description**: The test accepts with `MessageTrace.Correlated("order-42")`.
- **Behavior**: A single dispatch runs. The correlation matches the store load key.
- **Expected outcome**: The row is keyed by `order-42` and the `process-order` definition.
- **Remarks**: `tests/LiteBus.Storage.UnitTests/Saga/`.

#### `PostgreSqlSagaInboxEndToEndTests.ProcessPendingAsync_with_EnableSaga_should_persist_state_in_postgresql`

- **Use case**: The correlation from accept metadata flows through the hook to the PostgreSQL primary key.
- **Test kind**: Integration
- **Description**: The accept carries correlation id `order-9001`.
- **Behavior**: The test loads by `SagaCorrelation` after dispatch.
- **Expected outcome**: The matching PostgreSQL row exists.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/PostgreSql/`.

#### `PostgreSqlSagaInboxEndToEndTests.ProcessPendingAsync_WithTenantScopedAccepts_ShouldPersistSeparateSagaRows`

- **Use case**: Inbox tenant metadata remains part of the saga key through dispatch and PostgreSQL persistence.
- **Test kind**: Integration
- **Description**: The test accepts two commands with one correlation identifier under `tenant-a` and `tenant-b`.
- **Behavior**: The hook creates tenant-scoped correlations. The store inserts two physical rows.
- **Expected outcome**: Each tenant loads state at step 1. An unscoped query returns both tenant identifiers.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/PostgreSql/`.

#### `PostgreSqlSagaOrchestrationDepthTests.ProcessPendingAsync_two_workflow_steps_should_advance_single_saga_instance`

- **Use case**: Two accepts with the same correlation id advance one saga row.
- **Test kind**: Integration
- **Description**: The test reuses a random correlation across reserve and capture accepts.
- **Behavior**: The hook rebuilds the same correlation on each dispatch.
- **Expected outcome**: A single row remains at version 2.
- **Remarks**: `tests/LiteBus.Storage.IntegrationTests/PostgreSql/`.

#### `LiteBusV6CompositionSmokeTests.AddV6CompositionSmoke_ShouldPersistSagaStateAcrossCorrelatedCommands`

- **Use case**: Sample composition correlates multiple commands on one saga instance.
- **Test kind**: Composition
- **Description**: Two accepts carry a fixed correlation id.
- **Behavior**: The two processor passes share the correlation.
- **Expected outcome**: One instance reaches `Step == 2`.
- **Remarks**: `tests/LiteBus.Runtime.UnitTests/Runtime/Composition/`.

### Out-of-Scope Use Cases

- Automatic correlation id generation.
- A `CausationId` in the saga primary key.
- Merging saga instances across tenants.
