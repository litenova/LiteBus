# Operations Composite Store

- **ID**: `storage.composite.operations-store`
- **Name**: Operations composite store
- **Maturity**: GA
- **Summary**: These composites bundle the dead-letter, retention, diagnostics, query, and purge roles that managers and operator tooling use.

## What It Does

`IInboxOperationsStore` combines `IInboxDeadLetterStore`, `IInboxRetentionStore`, `IInboxDiagnosticsStore`, `IInboxMessageQuery`, and `IInboxPurgeStore`. `IOutboxOperationsStore` combines the matching outbox roles. `InboxManager` and `OutboxManager` depend on the operations composite for HTTP management, cleanup services, and schema info endpoints.

## Public Surface

### Consumer Contracts

| Type | Role |
| --- | --- |
| `IInboxOperationsStore` | Inbox dead-letter, retention, diagnostics, query, purge composite |
| `IOutboxOperationsStore` | Outbox operations composite |
| Fine-grained operations interfaces | Narrow dependencies for callers that need one role |
| `IInboxManager` / `IOutboxManager` | Application and ASP.NET operator facades |

### Invocation

| Method family | Typical caller |
| --- | --- |
| `RequeueAsync` | Managers and management HTTP |
| `DeleteCompletedOlderThanAsync` / `DeletePublishedOlderThanAsync` | Cleanup background services |
| `GetStatusCountsAsync` / `GetSchemaInfoAsync` | OpenTelemetry gauges and management HTTP |
| `QueryAsync` / `PurgeAsync` | Operator tooling and management HTTP |

### Registration

- The operations composite is the same singleton as the append and processing roles. Managers resolve `IInboxOperationsStore` / `IOutboxOperationsStore` from DI.

### Configuration

| Option surface | Purpose |
| --- | --- |
| Retention options on processor/host | Cleanup schedule for retention role |
| Application auth on management HTTP | Protection for purge and query in production |

### Extension Points

- Custom stores implement all operations roles on the registered singleton. The composite is a typing aggregate.

## Packages

| Package | Role |
| --- | --- |
| `LiteBus.Inbox.Abstractions` | `IInboxOperationsStore` |
| `LiteBus.Outbox.Abstractions` | `IOutboxOperationsStore` |
| `LiteBus.Inbox`, `LiteBus.Outbox` | Manager implementations |

## Requires

- A storage adapter registered on the parent module
- For HTTP operations, `LiteBus.Extensions.AspNetCore` and application auth

## Invariants

- The operations composite is the same singleton instance as the append and processing roles.
- Operations APIs do not lease rows for dispatch.
- Fine-grained interfaces remain available for narrow dependencies.

## Non-Goals

- The operations composite does not start or pause processors. Processor control APIs on managers are separate from store roles.
- It does not validate broker connectivity.

## Observability

| Meter | Instrument | Type | When observed | Tags | Operations role |
| --- | --- | --- | --- | --- | --- |
| `LiteBus.Inbox` | `litebus.inbox.queue.depth` | Observable gauge | OpenTelemetry scrape | `litebus.inbox.status` | Diagnostics `GetStatusCountsAsync` |
| `LiteBus.Outbox` | `litebus.outbox.queue.depth` | Observable gauge | OpenTelemetry scrape | `litebus.outbox.status` | Diagnostics `GetStatusCountsAsync` |
| `LiteBus.Inbox` | `litebus.inbox.cleanup.errors` | Counter | Retention service failure | none | Retention role |
| `LiteBus.Outbox` | `litebus.outbox.cleanup.errors` | Counter | Retention service failure | none | Retention role |

Management HTTP exposes human-readable schema info. Purge returns affected counts without a dedicated meter.

## Related Docs

- [Operations management](../durable-core/operations-management.md)
- [Custom stores and dispatchers](../../extending/custom-stores-and-dispatchers.md)

## Test Coverage

### `LiteBus.Storage.Testing`

- `InboxStoreContractTests.RequeueDeadLetterAsync_ShouldReturnEnvelopeToPending` proves the dead-letter slice: `RequeueAsync` returns a dead-lettered row to pending.
- `InboxRetentionStoreContractTests.DeleteCompletedOlderThanAsync_ShouldRemoveEligibleRows` proves the retention slice: eligible terminal rows are removed.
- `InboxStoreContractTests.GetStatusCountsAsync_ShouldGroupByStatus` proves the diagnostics slice: per-status counts are returned.
- `InboxStoreContractTests.QueryAsync_ShouldFilterAndPageByCreatedAt` proves the query slice: filtered, paged reads return a continuation token.
- `InboxStoreContractTests.PurgeAsync_ShouldDeleteMatchingRows` proves the purge slice: only matching rows are deleted and the count is returned.
- `OutboxStoreContractTests.RequeueDeadLetterAsync_ShouldReturnMessageToPending`, `OutboxRetentionStoreContractTests.DeletePublishedOlderThanAsync_ShouldRemoveEligibleRows`, `OutboxStoreContractTests.GetStatusCountsAsync_ShouldGroupByStatus`, `OutboxStoreContractTests.QueryAsync_ShouldFilterAndPageByCreatedAt`, and `OutboxStoreContractTests.PurgeAsync_ShouldDeleteMatchingRows` prove the matching outbox slices.

### `LiteBus.Storage.UnitTests`

- `InboxRetentionStoreContractTests` and `OutboxRetentionStoreContractTests` run the retention slices against the InMemory stores.

Full suite lists live on the adapter pages in this catalog; this page lists only the operations slices.
