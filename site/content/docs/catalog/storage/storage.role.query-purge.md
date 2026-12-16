# Query and Purge Store Roles

- **ID**: `storage.role.query-purge`
- **Name**: Query and purge store roles
- **Maturity**: GA
- **Summary**: Provides filtered message queries and destructive purge for operator tooling.

## What It Does

`IInboxMessageQuery` / `IOutboxMessageQuery` return paged envelopes matching filters (status, contract, time range, tenant, correlation). `IInboxPurgeStore` / `IOutboxPurgeStore` delete rows matching purge predicates for support and test cleanup. These roles sit on the operations composite store alongside diagnostics and dead-letter APIs. Managers and ASP.NET management endpoints expose query and purge to authenticated operators.

## Public Surface

### Consumer Contracts

| Type | Role |
| --- | --- |
| `IInboxMessageQuery` / `IOutboxMessageQuery` | Filtered, paged reads |
| `IInboxPurgeStore` / `IOutboxPurgeStore` | Predicate-based destructive delete |
| `InboxMessagePage` / `OutboxMessagePage` | Continuation-token paging results |
| Query and purge filter types | Status, contract, time range, tenant, correlation predicates |

### Invocation

| Method | Typical caller |
| --- | --- |
| `QueryAsync` | `IInboxManager` / `IOutboxManager`, management HTTP endpoints |
| `PurgeAsync` | Operator tooling, test cleanup, management HTTP endpoints |

### Registration

- The operations composite sits on the singleton store. Managers resolve the query and purge interfaces from DI.

### Configuration

- Authentication and authorization stay at the application edge for production purge. The store configures nothing.

### Extension Points

- Custom stores must honor the paging contracts and return purge affected-row counts.

## Packages

| Package | Role |
| --- | --- |
| `LiteBus.Inbox.Abstractions` | Query and purge interfaces |
| `LiteBus.Outbox.Abstractions` | Query and purge interfaces |
| `LiteBus.Extensions.AspNetCore` | HTTP management surfaces |

## Requires

- An operations composite store on the singleton adapter
- Authentication and authorization at the application edge for production purge

## Invariants

- Query returns `InboxMessagePage` / `OutboxMessagePage` with continuation tokens per store policy.
- Purge is destructive and not limited to terminal rows unless the filter says so.
- Purge and retention serve different purposes. Retention is scheduled terminal cleanup, while purge is operator-driven filtered delete.
- A null filter tenant means no tenant restriction. An empty string matches only unscoped rows. Stored and requested tenants are compared through normalized values on every adapter.

## Non-Goals

- It does not search full text inside JSON payloads.
- It does not query across databases.
- It does not export messages before purge.

## Observability

| Signal | Source | Notes |
| --- | --- | --- |
| Purge affected row count | `PurgeAsync` return value | Applications should audit operator purge calls |
| Queue depth change | `litebus.inbox.queue.depth` / `litebus.outbox.queue.depth` | Counts for purged statuses drop on the next scrape |
| Management HTTP | Application logs | No built-in LiteBus audit log for query and purge |

There are no dedicated query or purge OpenTelemetry instruments.

## Related Docs

- [Operations management](../durable-core/operations-management.md)
- [ASP.NET management endpoints](../hosting/aspnet-management-endpoints.md)

## Test Coverage

### `LiteBus.Storage.Testing`

- `InboxStoreContractTests.QueryAsync_ShouldFilterAndPageByCreatedAt` proves filtered, paged inbox queries return a continuation token when more rows exist.
- `OutboxStoreContractTests.QueryAsync_ShouldFilterAndPageByCreatedAt` proves the same paging for outbox queries. Inherited by all outbox backends.
- `InboxStoreContractTests.PurgeAsync_ShouldDeleteMatchingRows` proves purge deletes only matching inbox rows and returns the count.
- `OutboxStoreContractTests.PurgeAsync_ShouldDeleteMatchingRows` proves the same destructive delete for outbox rows.

Untested: ASP.NET management HTTP query and purge endpoints in the hosting axis, and full-text search inside JSON payloads. Out of scope: cross-database federated query across store instances, export or backup before purge, and scheduled terminal cleanup, which belongs to the retention role.
