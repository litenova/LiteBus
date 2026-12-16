# SQLite Audit Storage

`LiteBus.Auditing.Storage.Sqlite` stores audit records as SQLite rows at schema version 1. `SqliteAuditTrail<TDocument>` stages a record for a successful mediation in the ambient SQLite transaction when one is registered, and `SqliteAuditChainStore<TDocument>` implements the `IAuditChainStore<TDocument>` port the chain engine runs on.

For what an audit record contains and how capture and linking work, see [Auditing](../concepts/auditing.md).

## Install

Reference `LiteBus.Auditing` and `LiteBus.Auditing.Storage.Sqlite`. The package builds on the shared `LiteBus.Storage.Sqlite` connection and schema helpers, so no database server is required.

## Register

```csharp
var connectionString = "Data Source=orders.db";

services.AddLiteBus(builder =>
{
    builder.AddAuditing(auditing => auditing
        .Capture(AuditCapture.WithChange())
        .UseSqliteStore(sqlite => sqlite.UseConnectionString(connectionString))
        .UseHashChain(chain => chain
            .CheckpointWhen(CheckpointPolicies.EveryRecords(100))));
});
```

`UseSqliteStore` on `AuditingModuleBuilder` records the open-generic trail and chain store the auditing module closes over the configured document type, with `SqliteAuditRecord` mapped by `SqliteAuditRecordMapper` and segmented by `SqliteAuditRecordSegmenter` unless the chain configuration names its own. Register one audit store per composition: registering a second store throws `LiteBusConfigurationException`.

## Schema Ownership

The module creates the three audit tables at host startup by default, because `EnsureSchemaCreationOnStartup` defaults to `true`. Call `DisableSchemaInitialization()` on `SqliteAuditModuleBuilder` when a migration pipeline owns the tables, and render the same script with `SqliteAuditSchema.GetCreateScript(options)`. The `auditing.sqlite.schema` diagnostic probe reports whether the tables match schema version 1.

## Options

| Option | Default | Notes |
| --- | --- | --- |
| `TableName` | `litebus_audit_records` | Audit records table |
| `HeadsTableName` | `litebus_audit_heads` | Segment heads table |
| `CheckpointsTableName` | `litebus_audit_checkpoints` | Checkpoints table |
| `MetadataTableName` | `litebus_schema_versions` | Shared schema version metadata table |
| `EnsureSchemaCreationOnStartup` | `true` | Creates or upgrades the tables when the host starts |
| `ValidateSchemaCreationOnStartup` | `true` | Validates the tables at startup |
| `EnableAppendOnlyTriggers` | `false` | Installs triggers that reject updates and deletes on the audit tables |

`SqliteAuditModuleBuilder` accepts a connection string, an existing `SqliteConnectionFactory`, an existing `SqliteConnection`, or `SqliteConnectionOptions`, plus `UseOptions(SqliteAuditStoreOptions)` and `EnableAppendOnlyTriggers()`. When several SQLite modules share one database file, register the shared defaults once with `UseSqliteDefaults` before the auditing module. The store capabilities report that success records join the business transaction, so a record for a successful mediation commits with the handler change when the ambient SQLite transaction provider is registered.

Resolve `IAuditChain` to operate on segments: `VerifyAsync` and `VerifyFromAsync` verify, `CutCheckpointAsync` cuts a checkpoint now, `ListSegmentsAsync` lists by filter, and `ExpireSegmentAsync` and `EraseAsync` delete. See [Auditing](../concepts/auditing.md#verifying-a-segment) and [Auditing](../concepts/auditing.md#segments-expiry-and-erasure).

## Limitations

Success audit records share the ambient transaction and roll back with it. Without a registered transaction provider, every record commits on its own connection instead, and composition reports the effective capture it selected.

Hash-chained appends serialize per segment through the segment head. The chain suits a compliance trail written at command volume, not a hot path that stages thousands of records per second into one segment. SQLite serializes writers across the whole database, so a shared audit database file also serializes against the inbox, outbox, and command stores that use it.

## Related Docs

- [Auditing](../concepts/auditing.md)
- [Marten Audit Storage](auditing-marten.md)
- [PostgreSQL Audit Storage](auditing-postgresql.md)
- [Entity Framework Core Audit Storage](auditing-entity-framework-core.md)
