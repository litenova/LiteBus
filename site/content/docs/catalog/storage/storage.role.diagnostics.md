# Diagnostics Store Role

- **ID**: `storage.role.diagnostics`
- **Name**: Diagnostics store role
- **Maturity**: GA
- **Summary**: Reports status counts, per-contract failure summaries, and schema metadata for operators, health probes, and queue depth metrics.

## What It Does

`IInboxDiagnosticsStore` and `IOutboxDiagnosticsStore` expose `GetStatusCountsAsync` and `GetSchemaInfoAsync`. Counts feed OpenTelemetry observable gauges (`litebus.inbox.queue.depth`, `litebus.outbox.queue.depth`) tagged by status.

`IOutboxDiagnosticsStore` also exposes `GetFailureSummaryAsync`, which returns one row per contract name and version that has `Failed` or `DeadLettered` messages, with per-status counts plus the latest error text and attempt time. Health probes use it to separate messages that fail on every attempt from a backlog that is only slow. Schema information reports the table schema version, the store component, and the configured object names for management endpoints and operator tooling.

## Public Surface

### Consumer Contracts

| Type | Role |
| --- | --- |
| `IInboxDiagnosticsStore` | Inbox status counts and schema metadata |
| `IOutboxDiagnosticsStore` | Outbox status counts and schema metadata |
| `InboxStatusCounts` / `OutboxStatusCounts` | Per-status row totals |
| `OutboxFailureSummary` | Per-contract failing counts with the latest error and attempt time |
| Schema info DTOs | Component, expected and recorded versions, and object names |

### Invocation

| Method | Typical caller |
| --- | --- |
| `GetStatusCountsAsync` | OpenTelemetry observable gauge callbacks, managers |
| `GetFailureSummaryAsync` | Health probes, `IOutboxManager` |
| `GetSchemaInfoAsync` | `IInboxManager` / `IOutboxManager`, management HTTP endpoints |

### Registration

- The operations composite sits on the singleton store. OpenTelemetry packages register gauge observers that call the diagnostics store at scrape time.

### Configuration

| Option surface | Purpose |
| --- | --- |
| Store options | Schema and table names, reflected in `GetSchemaInfoAsync` |
| OpenTelemetry host registration | Host registration of `AddLiteBusInboxMetrics()` / `AddLiteBusOutboxMetrics()`, required for gauges |

### Extension Points

- Custom stores must return live counts (not indefinitely cached) and schema information matching the configured object names.

## Packages

| Package | Role |
| --- | --- |
| `LiteBus.Inbox.Abstractions` | `IInboxDiagnosticsStore` |
| `LiteBus.Outbox.Abstractions` | `IOutboxDiagnosticsStore` |
| `LiteBus.Inbox.Extensions.OpenTelemetry` | Queue depth gauges |
| `LiteBus.Outbox.Extensions.OpenTelemetry` | Queue depth gauges |

## Requires

- A registered operations composite store
- For PostgreSQL schema probes, the `storage.postgresql.schema-management` diagnostic checks, which are separate from counts

## Invariants

- Status counts reflect the store truth at query time. They are not cached indefinitely.
- For PostgreSQL, schema information reports the recorded version from `litebus_schema_versions` against the expected `CurrentSchemaVersion` (inbox 1, outbox 2).
- EF Core and InMemory stores report logical store version 1 with the configured object names.
- Native SQLite stores read the recorded version from the SQLite metadata store against expected version 1.

## Non-Goals

- It does not replace per-message failure drill-down (query role and management APIs).
- It does not replace PostgreSQL `ValidateAsync` drift detection.
- It does not emit broker connectivity diagnostics.

## Observability

| Meter | Instrument | Type | When observed | Tags | Storage coupling |
| --- | --- | --- | --- | --- | --- |
| `LiteBus.Inbox` | `litebus.inbox.queue.depth` | Observable gauge | Each OpenTelemetry scrape | `litebus.inbox.status` (`Pending`, `Processing`, `Completed`, `Failed`, `DeadLettered`) | `GetStatusCountsAsync` on inbox diagnostics store |
| `LiteBus.Outbox` | `litebus.outbox.queue.depth` | Observable gauge | Each OpenTelemetry scrape | `litebus.outbox.status` (`Pending`, `Publishing`, `Published`, `Failed`, `DeadLettered`) | `GetStatusCountsAsync` on outbox diagnostics store |

| Probe / API | Source | Purpose |
| --- | --- | --- |
| `inbox.postgresql.schema` / `outbox.postgresql.schema` | `IDiagnosticCheck` | Schema drift detection (PostgreSQL adapters) |
| Management `GET` schema info | `GetSchemaInfoAsync` | Human-readable schema version and object names |

Instrument names are public constants on `LiteBusInboxTelemetry` and `LiteBusOutboxTelemetry`. Renames are breaking changes.

## Related Docs

- [Architecture: OpenTelemetry metric catalog](../../architecture/README.md#opentelemetry-metric-catalog)
- [Hosted services: Diagnostic probes](../../architecture/hosted-services.md)

## Test Coverage

### `LiteBus.Storage.Testing`

- `InboxStoreContractTests.GetStatusCountsAsync_ShouldGroupByStatus` proves per-status counts match the stored rows.
- `OutboxStoreContractTests.GetStatusCountsAsync_ShouldGroupByStatus` proves the same grouping for outbox rows. Inherited by PostgreSQL, EF Core, InMemory, and SQLite outbox suites.
- `OutboxStoreContractTests.GetFailureSummaryAsync_WithFailedAndDeadLetteredContracts_ShouldGroupCountsByContract`, `GetFailureSummaryAsync_WithTwoFailuresForOneContract_ShouldReportMostRecentError`, and `GetFailureSummaryAsync_WhenNothingIsFailing_ShouldReturnEmpty` prove the per-contract failure summary.

### `LiteBus.Storage.UnitTests`

- `InMemoryInboxGetAllFilterTests.GetAll_WithStatusAndContractName_ShouldFilterResults` and `InMemoryOutboxGetAllFilterTests.GetAll_WithStatusAndContractName_ShouldFilterResults` cover filtered diagnostics reads against the InMemory stores.

Full suite lists live on the adapter pages in this catalog; this page lists only the diagnostics slices.
