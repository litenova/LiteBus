# Roadmap: Storage Implementation Consolidation

**Priority:** High (maintainability)
**Production tier:** Not shipped: internal refactor only; no consumer-facing API change when done correctly
**Status:** Planned

## Summary

The current storage packages contain **folder-level** shared helpers under `src/LiteBus.Storage.EntityFrameworkCore/Stores/` and `src/LiteBus.Storage.PostgreSql/Stores/`. Inbox and outbox adapters still carry large, parallel implementations (`PostgreSqlInboxStore`, `PostgreSqlOutboxStore`, `EfCoreInboxStore`, `EfCoreOutboxStore`).

This roadmap item tracks the consolidation of the duplicated store implementations. The shared lease, persist, batch idempotency, and query paths collapse into generic relational store cores, while axis-specific packages remain thin typed facades and public store interfaces stay unchanged.

## Problem

| Symptom | Impact |
| --- | --- |
| Duplicated SQL/EF logic between inbox and outbox stores | Bug fixes and correctness changes (for example atomic `PersistAsync`) must land twice |
| Partial helper extraction only | `PostgreSqlBatchIdempotencyLookup` and `EfCoreBulkUpdateCapabilities` reduce duplication but do not unify the store orchestration |
| Duplicate orchestration remains above the line-reduction target | Reviewers cannot apply one storage correctness fix to both axes |
| Contract tests pass per adapter | Correctness is proven, but implementation drift risk grows with each broker or provider addition |

The processor implementation in `LiteBus.Messaging/Processing/` uses the target structure: one shared processor engine behind axis-specific shells.

## Goal

Introduce internal generic store cores (working names below) inside existing layer-3 packages, with **no new NuGet package IDs**:

```text
LiteBus.Storage.PostgreSql/Stores/
  RelationalPostgreSqlMessageStore<TEnvelope, TRowMapper>
  (existing helpers: WorkSignal, batch idempotency, UUID parameters)

LiteBus.Storage.EntityFrameworkCore/Stores/
  RelationalEfCoreMessageStore<TEntity, TEnvelope, TMapper>
  (existing helpers: bulk update capabilities, provider-specific lease SQL)

LiteBus.Inbox.Storage.PostgreSql/   to thin PostgreSqlInboxStore facade
LiteBus.Outbox.Storage.PostgreSql/  to thin PostgreSqlOutboxStore facade
LiteBus.Inbox.Storage.EntityFrameworkCore/  to thin EfCoreInboxStore facade
LiteBus.Outbox.Storage.EntityFrameworkCore/ to thin EfCoreOutboxStore facade
```

Public surfaces (`IInboxStore`, `IOutboxStore`, `IInboxProcessingStore`, `IOutboxProcessingStore`, module builders, options types) **must not break**. Consumers continue to install the same adapter packages.

## Non-Goals

- Merging inbox and outbox into one package or one table
- A `LiteBus.Storage.Core` meta-package (forbidden by the package policy)
- Changing persisted envelope field semantics or schema version
- InMemory store dedup beyond small shared helpers (InMemory stores are already small)
- SQL Server-specific storage adapters (separate roadmap item in [Roadmap](README.md))

## Design Constraints

Follow [Dependency graph](../architecture/dependency-graph.md) dependency role rules:

| Rule | Application |
| --- | --- |
| Technology adapters | Generic cores live in `LiteBus.Storage.PostgreSql` and `LiteBus.Storage.EntityFrameworkCore` only |
| Feature bridges | Inbox/outbox storage packages reference the matching technology adapter, and they supply axis-specific mappers and table options |
| Abstractions stay abstract | Store interfaces remain in `*.Abstractions`. Mappers implement internal ports, not broker SDK types on public API. |
| Tests prove behavior | `LiteBus.Storage.Testing` contract bases must pass unchanged. Add concurrent persist and batch idempotency regressions if cores move. |

## Proposed Architecture

```mermaid
flowchart TB
  subgraph abstractions [Durable contracts]
    IInboxStore[IInboxStore / IInboxProcessingStore]
    IOutboxStore[IOutboxStore / IOutboxProcessingStore]
  end

  subgraph adapters [Feature bridges thin facades]
    PgInbox[PostgreSqlInboxStore]
    PgOutbox[PostgreSqlOutboxStore]
    EfInbox[EfCoreInboxStore]
    EfOutbox[EfCoreOutboxStore]
  end

  subgraph shared [Technology adapter Stores folder]
    PgCore[RelationalPostgreSqlMessageStore TEnvelope]
    EfCore[RelationalEfCoreMessageStore TEntity TEnvelope]
    Helpers[BatchIdempotency WorkSignal BulkUpdate]
  end

  IInboxStore --> PgInbox
  IOutboxStore --> PgOutbox
  IInboxStore --> EfInbox
  IOutboxStore --> EfOutbox
  PgInbox --> PgCore
  PgOutbox --> PgCore
  EfInbox --> EfCore
  EfOutbox --> EfCore
  PgCore --> Helpers
  EfCore --> Helpers
```

### Port Interfaces (Internal)

Define small internal ports in the technology adapter, implemented by axis mappers in feature bridges:

| Port | Responsibility |
| --- | --- |
| `IRelationalEnvelopeMapper<TEnvelope, TRead>` | Map row/entity to and from envelope; status enum mapping |
| `IRelationalLeasePolicy` | Status names for in-flight, terminal transitions, lease column names |
| `IRelationalStoreOptions` | Table name, schema, tenant filter hooks |

PostgreSQL and EF paths share **orchestration** (lease batch, persist with owner guard, requeue, retention queries). They do not share SQL text or EF entity types.

## Phased Delivery

### Phase 1: PostgreSQL Core (Highest Duplication)

1. Extract `RelationalPostgreSqlMessageStore<TEnvelope>` with lease, persist, add batch, requeue, diagnostics count.
2. Reduce `PostgreSqlInboxStore` and `PostgreSqlOutboxStore` to mapper + options wiring.
3. Run full `InboxStoreContractTests` and `OutboxStoreContractTests` on PostgreSQL adapters.
4. Target **>=50% line reduction** in the two PostgreSQL store files.

This phase is one focused PR, and CI needs Docker PostgreSQL for integration.

### Phase 2: EF Core Core

1. Extract `RelationalEfCoreMessageStore<TEntity, TEnvelope>` using existing `EfCoreBulkUpdateCapabilities` and lease SQL components.
2. Thin `EfCoreInboxStore` / `EfCoreOutboxStore`.
3. Extend concurrent persist contract tests to both axes after refactor.
4. Extend the MySQL store contract suites (`EfCoreInboxStoreMySqlContractTests`, `EfCoreOutboxStoreMySqlContractTests`, which run against `mysql:8.4` or `LITEBUS_TEST_MYSQL_CONNECTION_STRING`) with concurrent persist coverage after the refactor.

This phase is one PR and follows the Phase 1 patterns.

### Phase 3: Documentation and Graph

1. Update [Dependency graph](../architecture/dependency-graph.md) with the `Stores/` layout.
2. Cross-link from [Custom stores and dispatchers](../extending/custom-stores-and-dispatchers.md) for adapter authors.
3. Record the completed refactor and its validation commands in [Changelog](https://github.com/litenova/LiteBus/blob/main/Changelog.md).

## Acceptance Criteria

| Criterion | Measure |
| --- | --- |
| No public API breaks | Same NuGet IDs, interfaces, and module builder methods |
| Line reduction | >=50% fewer lines in the inbox and outbox PG store files, and >=40% in the EF store files |
| Contract parity | All storage contract tests pass for InMemory, PostgreSQL, EF (PostgreSQL + SQL Server where applicable) |
| Correctness preserved | Atomic terminal persist (`lease_owner` + in-flight guard), batch idempotency, NOTIFY work signal unchanged |
| Single fix path | One change in relational core fixes both axes (demonstrate with a controlled bugfix or shared metric) |
| Role compliance | No technology adapter references a feature bridge. Generic parameters and internal mapper contracts point in the allowed direction. |

## Risks and Mitigations

| Risk | Mitigation |
| --- | --- |
| Generic abstraction leaks axis semantics | Keep status/terminal mapping in axis mappers, and the core only orchestrates |
| EF provider differences (SQL Server, MySQL, SQLite) | Keep provider-specific lease SQL in the existing `Leasing/` folder, and the core delegates |
| Large PR hard to review | Ship Phase 1 (PG) and Phase 2 (EF) separately, with no behavior-change commits mixed with moves |
| Test flakiness during move | Run contract tests after each extraction step, and avoid renaming public test hooks |

## Relationship to Other Work

| Item | Relationship |
| --- | --- |
| [Messaging/Processing structure](../architecture/README.md) | Current example of the same "folder not package" pattern |
| [Storage integration suites](../testing/integration-tests.md) | Behavioral foundation for this roadmap, not a substitute for shared implementation |
| SQL Server storage adapters | Future packages that should consume the relational EF core once it exists |

## When to Schedule

Prioritize this work when:

- A second storage correctness fix would require duplicate edits in inbox and outbox stores, or
- A new storage provider (for example SQL Server) would copy a third large facade.

## Tracking

| Field | Value |
| --- | --- |
| Roadmap ID | `RM-STORAGE-DEDUP-01` |
| Priority | High |
| Owner | Platform / storage maintainers |
| Target release | Unscheduled |
| Matrix impact | Consolidates the duplicate relational store paths covered by [Integration Tests](../testing/integration-tests.md) |

## Next

- [Roadmap](README.md): future work index
- [Custom stores and dispatchers](../extending/custom-stores-and-dispatchers.md): adapter author guide
- [PostgreSQL schema management](../integrations/postgresql-schema-management.md): current schema invariants
- [Integration Tests](../testing/integration-tests.md): storage regression suites
