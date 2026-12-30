# Operations

Operations covers running LiteBus durable messaging in production with health probes, management routes, and message state checks. This section gives you the registration steps, route inventory, security settings, and triage procedures for inbox and outbox processing.

Prerequisites: a composed LiteBus application with storage registered on each durable axis you run. See [Durable Messaging](../durable-messaging/README.md) for module composition.

## Production Readiness Checklist

Work through this list before you expose durable messaging to production traffic:

- [ ] Register at least one `IDiagnosticCheck` probe on the inbox or outbox builder, or confirm a library probe from your storage or transport packages appears in the manifest.
- [ ] Map health checks through ASP.NET Core or `GET /litebus/health` and confirm the aggregate status is healthy with `FailHealthWhenNoProbes` left at its default `true`.
- [ ] Add the OpenTelemetry package for each axis you run and subscribe its meter and activity source in your tracer and meter providers.
- [ ] Authenticate management route callers with an ASP.NET Core policy and leave `AllowAnonymousManagement` at `false`.
- [ ] Confirm schema probes pass after your deploy migrations run, and record the expected schema version for each store.
- [ ] Set queue-depth and dead-letter alerts on the inbox and outbox meters, using oldest pending age to measure publication and execution lag.
- [ ] Rehearse a processor drain from automation and from application code before the first production deploy.
- [ ] Store payload encryption keys in your secret store, back them up, and document the restore procedure before you enable encryption.
- [ ] Validate tenant identifiers at the API edge and audit the `tenant_id` column when you run multiple tenants.
- [ ] Size each host database connection pool from its listener, processor, handler, and request holders combined.

## Task Index

| Task | Page |
| --- | --- |
| Register probes, health checks, traces, and metrics | [Diagnostics, Health Checks, and Telemetry](diagnostics-and-health.md) |
| Map management routes and read inbox and outbox states | [Management Endpoints and Message States](management-endpoints.md) |
| Encrypt payloads and scope leases and routing by tenant | [Security, Encryption, and Tenancy](security-and-tenancy.md) |
| Triage stuck leases, poison messages, and drains | [Runbook, Troubleshooting, and Performance](runbook-and-troubleshooting.md) |
| Look up option defaults and the effect of changing each one | [Options and Defaults Reference](defaults.md) |

## Control Processors

You pause, resume, and drain processor loops through `IInboxProcessorControl` and `IOutboxProcessorControl`. The management HTTP endpoints wrap the same contracts, so automation and application code report and change the same state. Post to the drain route before a deploy, or call `DrainAsync` from application code. [Runbook, Troubleshooting, and Performance](runbook-and-troubleshooting.md) gives the drain procedure, and [Management Endpoints and Message States](management-endpoints.md) lists every route.

## Limits

Mediation alone persists nothing, so durable processing needs a store and a processor host on each axis you run. The management routes for an axis return 404 when that axis is not registered. Probes and meters are opt-in per package, so register at least one probe before you rely on health and add the matching `*.Extensions.OpenTelemetry` package before you expect metrics.

## Next

- [Diagnostics, Health Checks, and Telemetry](diagnostics-and-health.md) -- register probes and export traces and metrics.
- [Management Endpoints and Message States](management-endpoints.md) -- map routes and read message lifecycle states.
- [Runbook, Troubleshooting, and Performance](runbook-and-troubleshooting.md) -- triage incidents and tune throughput.
