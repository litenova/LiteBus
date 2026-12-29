# Management Endpoints and Message States

Management endpoints expose inbox and outbox routes for querying messages, controlling processors, and running retention. Each durable row also carries a status that names its current owner, from the writer through the leased processor to a terminal outcome.

Prerequisites: `LiteBus.Extensions.AspNetCore` and a registered inbox or outbox manager. See [ASP.NET Core Integration](../integrations/aspnetcore.md) for host registration.

## Why and When to Use

Operators need a supported surface for inspection and control that does not read store tables or broker SDK types directly. These routes give that surface over the manager and processor-control contracts, so the same HTTP model works on in-memory, PostgreSQL, SQLite, and custom stores. Use the routes from automation and runbooks, and use the manager interfaces from application code when you need the same operations in-process. Do not edit durable rows directly to replay or purge work, because the manager operations reset lease, attempt, and error fields consistently.

## Map the Routes

Register management services, authenticate callers, then map the routes:

```csharp
builder.Services.AddLiteBusManagement(options =>
{
    options.AuthorizationPolicy = "LiteBusOperator";
    options.FailHealthWhenNoProbes = true;
});

var app = builder.Build();
app.UseAuthentication();
app.UseAuthorization();
app.AddLiteBusManagementEndpoints();
app.Run();
```

Hosts that map through `IEndpointRouteBuilder` can call `AddLiteBusManagementEndpoints()` directly, and LiteBus trims leading and trailing slashes from `RoutePrefix` before it builds route templates. When an axis is not registered on the host, requests under that axis prefix return 404 with an axis-not-configured message instead of 500.

## Authorization

When `AllowAnonymousManagement` is `false` (the default) and no `AuthorizationPolicy` is set, routes require the default authorization policy through `RequireAuthorization()`. When `AuthorizationPolicy` contains a policy name, every route requires that policy. Whether an unauthenticated caller receives 401 or 403 depends on your host authentication scheme and authorization setup. Set `AllowAnonymousManagement` to `true` only for local demos and isolated test hosts whose network boundary already limits access.

## Options

| Property | Default | Notes |
| --- | --- | --- |
| `RoutePrefix` | `litebus` | Prefix applied to every route |
| `AllowAnonymousManagement` | `false` | Set `true` only for local demos |
| `AuthorizationPolicy` | `null` | Named policy applied to all routes |
| `FailHealthWhenNoProbes` | `true` | Health fails when no probe is registered |
| `DiagnosticChecks.Timeout` | 5 seconds | Per-probe health timeout |
| `DiagnosticChecks.MaxParallelism` | 4 | Maximum concurrent probes |
| `DiagnosticChecks.RunTimeout` | `null` | Whole-run budget, derived when `null` |
| `DefaultDrainTimeout` | 30 seconds | Drain timeout when a request omits one |
| `MaxDrainTimeout` | 5 minutes | Largest drain timeout a request may pass |
| `MaxPageSize` | 100 | Largest message-query page a request may pass |
| `MaxBulkMessageIds` | 1,000 | Largest identifier set for query, requeue, or purge |

LiteBus validates page size, identifier count, and drain timeout before any manager call, so operator traffic cannot request unbounded store work.

## Route Inventory

The table uses the default `litebus` prefix. Outbox routes mirror inbox routes with `/outbox` in place of `/inbox`, giving 13 routes per axis plus the health route. Set `RoutePrefix` to change the prefix on every route.

| Route | Method | Contract |
| --- | --- | --- |
| `/litebus/inbox/messages` | `GET` | Query a page through `IInboxManager.QueryAsync` |
| `/litebus/inbox/messages/{messageId}` | `GET` | Return one envelope or 404 |
| `/litebus/inbox/messages/requeue` | `POST` | Requeue selected message identifiers |
| `/litebus/inbox/messages/requeue-dead-letters` | `POST` | Requeue all dead-lettered rows through paged manager operations |
| `/litebus/inbox/messages` | `DELETE` | Purge a filtered set, with `confirm: true` required when unrestricted |
| `/litebus/inbox/status-counts` | `GET` | Return counts grouped by inbox status |
| `/litebus/inbox/schema` | `GET` | Return logical or physical store schema metadata |
| `/litebus/inbox/retention/status` | `GET` | Return the latest retention run status |
| `/litebus/inbox/retention/purge` | `POST` | Run retention immediately |
| `/litebus/inbox/processor/state` | `GET` | Return processor state or 404 when the processor is disabled |
| `/litebus/inbox/processor/pause` | `POST` | Pause the processor after its active pass |
| `/litebus/inbox/processor/resume` | `POST` | Resume processor leasing |
| `/litebus/inbox/processor/drain` | `POST` | Drain once, using `timeoutSeconds` or the configured default |
| `/litebus/outbox/messages` | `GET` | Query a page through `IOutboxManager.QueryAsync` |
| `/litebus/outbox/messages/{messageId}` | `GET` | Return one envelope or 404 |
| `/litebus/outbox/messages/requeue` | `POST` | Requeue selected message identifiers |
| `/litebus/outbox/messages/requeue-dead-letters` | `POST` | Requeue all dead-lettered rows through paged manager operations |
| `/litebus/outbox/messages` | `DELETE` | Purge a filtered set, with `confirm: true` required when unrestricted |
| `/litebus/outbox/status-counts` | `GET` | Return counts grouped by outbox status |
| `/litebus/outbox/schema` | `GET` | Return logical or physical store schema metadata |
| `/litebus/outbox/retention/status` | `GET` | Return the latest retention run status |
| `/litebus/outbox/retention/purge` | `POST` | Run retention immediately |
| `/litebus/outbox/processor/state` | `GET` | Return processor state or 404 when the processor is disabled |
| `/litebus/outbox/processor/pause` | `POST` | Pause the processor after its active pass |
| `/litebus/outbox/processor/resume` | `POST` | Resume processor leasing |
| `/litebus/outbox/processor/drain` | `POST` | Drain once, using `timeoutSeconds` or the configured default |
| `/litebus/health` | `GET` | Run diagnostic checks from `LiteBusHostManifest` |

The health route returns each probe name, status, description, and data, returns 200 only when the aggregate result is healthy, and returns 503 for degraded or unhealthy results. Management routes define no separate meter, so you read queue depth and processor outcomes from the axis meters in [Diagnostics, Health Checks, and Telemetry](diagnostics-and-health.md).

## Query Messages

The message query routes bind the axis filter type and pagination from the query string, and repeatable parameters accept multiple values:

| Parameter | Applies to | Notes |
| --- | --- | --- |
| `messageId`, `messageIds` | Both axes | One row or an identifier set, capped by `MaxBulkMessageIds` |
| `statuses` | Both axes | `InboxStatus` or `OutboxStatus` values |
| `contractName` | Both axes | Stable contract name |
| `topic` | Outbox only | Publication topic |
| `correlationId`, `causationId` | Both axes | Trace identifiers |
| `tenantId` | Both axes | Tenant identifier |
| `createdAfter`, `createdBefore` | Both axes | Inclusive `CreatedAt` bounds |
| `pageSize` | Both axes | Default 50, between 1 and `MaxPageSize` |
| `cursor` | Both axes | Opaque cursor from a previous page |

Responses carry the page items with `hasMore` and `nextCursor`, so you pass `nextCursor` as `cursor` until `hasMore` is false. Identifier sets larger than `MaxBulkMessageIds` return 400.

## Requeue, Purge, and Drain

Requeue takes a JSON body with the identifiers to replay:

```json
{ "messageIds": ["3fa85f64-5717-4562-b3fc-2c963f66afa6"] }
```

The response reports requested and requeued counts, identifier sets larger than `MaxBulkMessageIds` return 400, and the dead-letter route takes no body and replays every dead-lettered row in pages of 200. Purge binds the same filter parameters as query, runs without a body when the filter narrows the target set, and requires a confirm body when unrestricted:

```json
{ "confirm": true }
```

Purge requests without `confirm: true` return 400, and the response reports the deleted count. Drain accepts an optional `timeoutSeconds` query value, uses `DefaultDrainTimeout` when the value is missing or non-positive, and returns 400 when the value exceeds `MaxDrainTimeout`. When the manager exists but the matching processor control is not registered, processor routes return 404 with a processor-not-enabled message.

## Status Codes and Errors

| Code | Meaning |
| --- | --- |
| 200 | Operation completed, with the result in the body |
| 400 | Invalid input or an operator safety rejection such as unconfirmed purge |
| 401 / 403 | Authorization refused the caller, depending on host setup |
| 404 | Unknown message id, unconfigured axis, or disabled processor |
| 503 | Health route ran and the aggregate status is not healthy |
| 500 | Unexpected manager or store failure |

Failures use `application/problem+json` with stable `type`, `title`, `status`, and `detail` values plus a `traceId` extension for host logs. Responses never include exception messages from managers, stores, or transport adapters.

## Outbox Message States

Writers create `Pending` rows through `IOutbox.EnqueueAsync`, and the pipelined processor leases due rows and persists terminal outcomes. The receipt confirms storage, not publication:

| Status | Meaning | Picked up again | Alert guidance |
| --- | --- | --- | --- |
| `Pending` | Stored, awaiting lease | Yes, when due | Alert on count growth and oldest-row age |
| `Publishing` | Leased by one processor instance | Only after lease expiry | Alert past `LeaseDuration` with no heartbeat |
| `Published` | Dispatched successfully, terminal | No | Do not alert, watch retention instead |
| `Failed` | Dispatch failed, retry at `VisibleAfter` | Yes, once visible | Early warning, page when it feeds dead letters |
| `DeadLettered` | Retries exhausted or retired on first failure, terminal | No, operator requeue only | Page on new dead letters per contract or error |

A `Publishing` row names its holder in `LeaseOwner`, `LeaseExpiresAt`, `LeaseGeneration`, and `LastAttemptedAt`. Requeueing through `IOutboxManager.RequeueAsync` or `RequeueDeadLettersAsync` resets the row to `Pending` with `AttemptCount` 0. Failed rows record `LastError` and `ErrorType` from the dispatch failure, and dead-lettering follows the retry policy, a non-retryable exception such as a refusal or missing handler, or the `ProcessorHookFailurePolicy.DeadLetter` hook policy.

## Inbox Message States

Writers create `Pending` rows through `IInbox.AcceptAsync`, and the receipt confirms storage, not execution. The lifecycle mirrors the outbox states with inbox actors:

| Status | Meaning | Picked up again | Alert guidance |
| --- | --- | --- | --- |
| `Pending` | Accepted, awaiting execution | Yes, when due | Alert on count growth and oldest-row age |
| `Processing` | Leased by one processor instance | Only after lease expiry | Alert past `LeaseDuration`, check `LastLeaseOwner` |
| `Completed` | Handler dispatch succeeded, terminal | No | Do not alert, watch retention instead |
| `Failed` | Dispatch failed, retry at `VisibleAfter` | Yes, once visible | Early warning, page when it feeds dead letters |
| `DeadLettered` | Retries exhausted or retired on first failure, terminal | No, operator requeue only | Page on new dead letters, inspect error fields |

Requeueing clears `FirstFailedAt`, `DeadLetteredAt`, `ErrorType`, and `LastError` along with the attempt reset. Fix the handler or downstream dependency before you replay, because replay runs the handler again under at-least-once delivery.

## Attempt Counts

Leasing a row charges the attempt, because `AsLeased` adds one to `AttemptCount` in the lease update, so a process that crashes mid-dispatch still spends an attempt. A dispatch cancelled by the caller token records no error and schedules no retry. When cancellation came from the processor pass token during shutdown or drain, the processor releases the lease back to `Pending` (or `Failed` when the row already carries `LastError`), clears the lease, and decrements `AttemptCount`, so shutdown leaves the counter where it was. Alert on dead-letter counts and oldest pending age rather than on attempt-count thresholds, because the retry policy already dead-letters exhausted rows and the counter cannot separate repeated failures from repeated leases after crashes.

Read live counts and rows through the manager APIs for dashboards, probes, and runbooks:

```csharp
var counts = await outboxManager.GetStatusCountsAsync(cancellationToken).ConfigureAwait(false);
var deadLettered = counts.TryGetValue(OutboxStatus.DeadLettered, out var total) ? total : 0;

var page = await outboxManager.QueryAsync(
    new OutboxMessageFilter { Statuses = [OutboxStatus.Pending] },
    new OutboxMessagePageRequest { PageSize = 100 },
    cancellationToken).ConfigureAwait(false);
var oldestPendingAge = page.Items.Count == 0
    ? TimeSpan.Zero
    : DateTimeOffset.UtcNow - page.Items.Min(message => message.CreatedAt);
```

## Query Filters in Application Code

`IInboxManager.QueryAsync` and `IOutboxManager.QueryAsync` take a filter and a page request, every filter field is optional, and unset fields do not narrow the result:

| Field | Inbox | Outbox |
| --- | --- | --- |
| `MessageId`, `MessageIds` | Yes | Yes |
| `Statuses` | `InboxStatus` values | `OutboxStatus` values |
| `ContractName` | Yes | Yes |
| `Topic` | No | Yes |
| `CorrelationId`, `CausationId` | Yes | Yes |
| `TenantId` | Yes | Yes |
| `CreatedAfter`, `CreatedBefore` | Inclusive bounds | Inclusive bounds |

The `DeadLettered` presets on both filter types match only dead-lettered rows. Page requests carry `PageSize` (default 50) and an opaque keyset `Cursor`, and each page returns its items with `HasMore` and `NextCursor`, so you pass `NextCursor` as the next `Cursor` until `HasMore` is false. `GetSchemaInfoAsync` returns the store component name with expected and recorded schema versions, `GetRetentionStatusAsync` reports whether cleanup is enabled with its period, interval, and last pass outcome, and `IOutboxManager.GetFailureSummaryAsync` returns per-contract failing counts with the latest error.

## Retention

Cleanup services delete terminal rows through `IInboxRetentionStore.DeleteCompletedOlderThanAsync` and `IOutboxRetentionStore.DeletePublishedOlderThanAsync` with a cutoff timestamp. Implementations compare the cutoff against the effective terminal timestamp, so a message accepted long ago but completed recently stays until the cutoff passes its completion time:

| Store | Effective timestamp |
| --- | --- |
| Inbox | `COALESCE(completed_at, created_at)` |
| Outbox | `COALESCE(published_at, created_at)` |

Retention runs on the cleanup background loop when `EnableCleanup` is on, or on demand through `RunRetentionPurgeAsync` and the retention purge route. Read `GetRetentionStatusAsync` before you purge by hand, so you confirm the loop policy and its last outcome.

## Guarantees and Limits

| Guaranteed | Not guaranteed |
| --- | --- |
| Drain stops new leases, in-flight work completes per processor options | Instant process exit without hosted-service stop |
| Auth enforced when configured on the host | Role rules beyond the ASP.NET Core setup you configure |
| Manager APIs and HTTP routes share the same operations | Direct row edits staying consistent with lease state |

## Next

- [Diagnostics, Health Checks, and Telemetry](diagnostics-and-health.md) -- register the probes behind `/litebus/health`.
- [Runbook, Troubleshooting, and Performance](runbook-and-troubleshooting.md) -- triage stuck rows and replay dead letters.
- [Security, Encryption, and Tenancy](security-and-tenancy.md) -- protect routes with authentication and tenant scoping.
