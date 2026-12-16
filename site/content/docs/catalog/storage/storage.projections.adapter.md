# Projections Storage Adapters

- **ID**: `storage.projections.adapter`
- **Package**: `LiteBus.Projections.Storage.EntityFrameworkCore` and `LiteBus.Projections.Storage.Marten` (feature bridges)
- **Shared dependency**: `LiteBus.Storage.EntityFrameworkCore` for the EF Core adapter; none for the Marten adapter (Marten is referenced directly)
- **Summary**: Two storage adapters persist projection processed-event state: `EfCoreProjectionModule<TContext>` on EF Core entities, and `MartenProjectionStorageModule` on Marten documents. The application selects one with a `Use*` extension on `ProjectionModuleBuilder`.

## Interface Methods

| Interface | Methods used in adapter |
| --- | --- |
| `IProjectionTransactionRunner` | `RunStatelessAsync`, `RunStatefulAsync`: runs one projection attempt (claim, apply, mark processed) in a single transaction |
| `EfCoreProjectionClaimStore` (EF Core, internal helper) | Stages a `ProjectionProcessedEventEntity` deduplication marker for one projection and event (`Claim`) and checks whether that marker already exists (`IsAlreadyClaimedAsync`) inside the current projection attempt; it is not a public interface |

## Registration

- EF Core: `projections.UseEntityFrameworkCoreStorage<TContext>(configure)` where `TContext` derives from `DbContext` and implements `IProjectionDbContext`. The optional action sets `EntityFrameworkCoreProjectionStoreOptions` (optional schema name, table name, provider override, and key accessors). The processed-event table defaults to `litebus_projection_processed_events`.
- Marten: `projections.UseMartenProjections(configure)` with an optional `MartenProjectionStoreOptions` action. The options type carries no settings yet; the store resolves the application-owned `IDocumentStore` from the container, so the connection and schema stay in the application Marten configuration. LiteBus does not register Marten; the application calls `AddMarten`.

```csharp
projections.UseEntityFrameworkCoreStorage<AppDbContext>();
projections.UseMartenProjections();
```

- The EF Core adapter maps `ProjectionProcessedEventEntity` through `ProjectionEntityFrameworkCoreModelExtensions` in the application `OnModelCreating`. The application owns its EF migrations.
- The Marten runner is registered as a singleton `IProjectionTransactionRunner` and resolves the messaging `IMessageSerializer`, `ProjectionOptions`, and `TimeProvider` from the container.

## Concurrency Model

- Each attempt claims the projector work, applies the read-model writes, and records the processed event in one transaction, so a crash rolls the attempt back and the event is retried instead of skipped.

## Observability

- There is no diagnostic probe in either adapter. The EF Core adapter relies on application migrations; the Marten adapter relies on the application Marten schema configuration.

## Test Coverage

### `LiteBus.Storage.IntegrationTests`

- `EfCoreProjectionStoreContractTests` inherits `ProjectionStoreContractTests` against the EF Core provider.
- `MartenProjectionIntegrationTests` inherits `ProjectionStoreContractTests` against Marten on PostgreSQL.

## Related Docs

- [storage.efcore.shared-infra](storage.efcore.shared-infra.md)
- [storage.efcore.schema-ownership](storage.efcore.schema-ownership.md)
- [storage.outbox.adapter.marten](storage.outbox.adapter.marten.md)
