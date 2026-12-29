# Marten Storage

Marten storage stores LiteBus documents and durable rows in PostgreSQL through the Marten document store you configure. You register Marten in the application and select the Marten adapters inside each LiteBus axis. The command, audit, saga, projection, and outbox writers then share sessions and commit boundaries with your handlers.

Prerequisites: [Transactional Outbox](../../durable-messaging/outbox.md), [Auditing](../../policies/auditing.md), and [Projections](../../policies/projections.md).

## Why and When to Use

Choose Marten storage when order, payment, and fulfillment handlers already stage Marten documents and you want the audit record, the idempotency claim, the saga state, the projection row, and the outbox insert to commit or roll back with the handler change. One PostgreSQL database holds the documents and the LiteBus tables, and one scoped session serves the mediation.

Do not choose Marten storage when the application has no Marten document store, when the write model lives in an EF Core `DbContext`, or when the application owns a transaction that Marten merely joins. For that last shape, use the PostgreSQL ambient transaction provider with a Marten session opened for that transaction. Do not point Marten and the outbox at different databases, because the transactional adapters resolve the session against the outbox database.

## Packages

LiteBus never registers Marten. Your application calls `AddMarten` against the same database the adapters use, and the adapters resolve the application-owned `IDocumentStore` and the scoped `IDocumentSession` from the current scope.

| Package | Store | Entry point |
| --- | --- | --- |
| `LiteBus.Outbox.Storage.PostgreSql` | PostgreSQL outbox store | `outbox.UsePostgreSqlStorage(...)` |
| `LiteBus.Outbox.Storage.Marten` | `MartenTransactionalOutbox` | `pg.UseMartenTransactionalOutbox()` |
| `LiteBus.Commands.Storage.Marten` | `MartenUnitOfWork`, `MartenIdempotencyStore` | `commands.UseMartenUnitOfWork()` |
| `LiteBus.Saga.Storage.Marten` | `MartenSagaStore` | `saga.UseMarten()` |
| `LiteBus.Auditing.Storage.Marten` | `MartenAuditTrail<TDocument>`, chain store | `auditing.UseMartenStore()` |
| `LiteBus.Projections.Storage.Marten` | `MartenProjectionTransactionRunner` | `projections.UseMartenProjections()` |

## Register the Command Axis

`MartenUnitOfWork` commits the scoped session only when the mediation succeeds. A denied, invalid, failed, or cancelled mediation disposes the session without saving, so staged documents roll back. The handler, guards, and completion handlers resolve the same scoped session, and everything staged during the mediation commits in one `SaveChangesAsync`.

`UseMartenIdempotencyStore` registers the store as a child module of the command module, so it exists only inside `AddCommands`. The module registers `IIdempotencyStore` as a singleton. Do not add it when your application registers its own `IIdempotencyStore`.

```csharp
var connectionString = "Host=localhost;Database=orders";

services.AddMarten(options =>
{
    options.Connection(connectionString);
});

services.AddLiteBus(builder =>
{
    builder.AddMessaging(messaging =>
    {
        messaging.UseFaultRefusalClassifier<MartenConcurrencyRefusalClassifier>();
    });
    builder.AddCommands(commands =>
    {
        commands.RegisterFromAssembly(typeof(PlaceOrderCommand).Assembly);
        commands.EnableIdempotency();
        commands.UseMartenUnitOfWork();
        commands.UseMartenIdempotencyStore(marten =>
        {
            marten.ClaimTimeout = TimeSpan.FromMinutes(10);
        });
        commands.UseMartenTenantSessions();
    });
    builder.AddAuditing(auditing => auditing
        .ForCommands()
        .UseMartenStore()
        .UseHashChain(chain => chain.CheckpointWhen(CheckpointPolicies.EveryRecords(100))));
});
```

Query mediations commit the same session through the query builder. Call its `UseUnitOfWork` hook with `MartenUnitOfWork` directly, because this package ships no query builder extension.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| `AddMarten` on the outbox database | Required | Adapters cannot resolve `IDocumentStore` or the scoped session |
| `UseMartenUnitOfWork()` | Required for session commits | Staged documents never save at mediation success |
| `UseMartenIdempotencyStore(...)` | Required for idempotency shortcuts | Claims have no store to write to |
| `UseMartenTenantSessions()` | Optional | Tenant factory is not registered for handlers that inject it |
| PostgreSQL outbox storage | Required for the Marten outbox | `UseMartenTransactionalOutbox()` has no builder to call on |

## Transactional Outbox over PostgreSQL

`MartenTransactionalOutbox` queues the schema-owned PostgreSQL outbox insert on the current Marten `IDocumentSession` with `QueueSqlCommand`. Use it when one Marten session serves reads and writes and opening an application-owned write transaction for every read is not acceptable. The handler and the writer resolve the same scoped session, so the document and the outbox row commit in one `SaveChangesAsync`. Disposing the session without saving stores neither. Processors publish from the singleton PostgreSQL store on their own connections, and only the enqueue path goes through the session.

```csharp
var session = scope.ServiceProvider.GetRequiredService<IDocumentSession>();
session.Store(order);
await transactionalOutbox.EnqueueAsync(new OrderSubmitted { OrderId = order.Id }, cancellationToken).ConfigureAwait(false);
await session.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
```

Register the adapter on the PostgreSQL storage builder, beside the data source the outbox store leases from.

```csharp
var dataSource = NpgsqlDataSource.Create(connectionString);

services.AddLiteBus(builder =>
{
    builder.AddOutbox(outbox =>
    {
        outbox.Contracts.Register<OrderSubmitted>("orders.events.submitted", 1);
        outbox.UsePostgreSqlStorage(pg =>
        {
            pg.UseDataSource(dataSource);
            pg.UseMartenTransactionalOutbox();
        });
        outbox.UseInProcessDispatch();
        outbox.EnableOutboxProcessor();
    });
});
```

The writer resolves duplicates before queueing, because the queued insert ends with `ON CONFLICT DO NOTHING` and reports nothing about skipped rows. Duplicate handling follows the envelope `IdempotencyConflictMode`. `ReturnExisting`, the default, returns the stored receipt without queueing a second row. `Strict` returns the stored receipt for a byte-identical replay and throws `IdempotencyConflictException` when the conflicting submission differs. Staging the same message twice in one session queues one row and returns `AlreadyEnqueued` for the second attempt.

`UseMartenTransactionalOutbox()` cannot combine with `EnableAmbientTransactionProvider()`. Both register `ITransactionalOutbox`, so module build throws `OutboxPostgreSqlStorageConfigurationException` when both are configured.

| Setup | Path | Commit boundary |
| --- | --- | --- |
| One Marten session serves reads and writes | `UseMartenTransactionalOutbox()` | Session `SaveChangesAsync` |
| Application owns the transaction | `EnableAmbientTransactionProvider()` | Application transaction commit |

Both paths write the same 19 columns through the schema-owned insert from `PostgreSqlOutboxSchema.CreateInsertStatement`, including the version 2 `handler` column. The difference is the commit boundary.

### Harvesting Domain Events

Call `HarvestDomainEvents()` on the PostgreSQL storage builder to register `MartenDomainEventHarvester` as a scoped `IDomainEventHarvester`. The staging completion handler runs the harvester before it drains the collector, so domain events buffered on tracked documents stage with the same session save.

```csharp
services.AddLiteBus(builder =>
{
    builder.AddOutbox(outbox =>
    {
        outbox.StageCollectedEvents();
        outbox.UsePostgreSqlStorage(pg =>
        {
            pg.UseDataSource(dataSource);
            pg.UseMartenTransactionalOutbox();
            pg.HarvestDomainEvents();
        });
    });
});
```

The harvester reads pending inserts, updates, and deletions of the scoped session. A deletion harvests only when it carries a document, as with `session.Delete(entity)`. `DeleteWhere` carries no document, so flows that delete by predicate collect events on `IDomainEventCollector` by hand. Documents implementing `IHasDomainEvents` harvest by default. Documents with their own event storage configure accessor pairs with `OutboxModuleBuilder.HarvestDomainEvents<TAggregate>`. The harvester clears events it moved from each document, so each event stages once, and harvesters run only when the mediation completed with `MediationOutcome.Succeeded`. See [Unit of Work and Domain Events](../../mediation/unit-of-work-and-domain-events.md) for the harvesting contract.

## Command Idempotency Claims

`MartenIdempotencyStore` remembers idempotency keys as Marten documents. A claim opens a short serializable session from `IDocumentStore` and commits it before returning, so a granted claim is visible to a concurrent claimant at once. A new key is granted with a claim token fenced into the document. An applied key replays the stored payload when the fingerprint matches or either side supplied none, and reports `FingerprintMismatch` when both sides supplied fingerprints that differ.

An unsettled claim within `ClaimTimeout` reports `InFlight`. An unsettled claim older than `ClaimTimeout` is taken over, and the new claimant receives a new token with the previous fingerprint and timestamp replaced. Completion or release lands only while the document still carries the token the caller was granted, so a settle after a takeover is a no-op and completing a key the caller does not hold stores nothing. `ClaimTimeout` defaults to five minutes, must be positive, and is measured on the messaging `TimeProvider`, so `UseTimeProvider` drives deterministic tests. Keep it longer than the longest mediation that claims through the store.

Two concurrent claims never both grant. A new-key race fails the loser with a unique violation, and a takeover race fails the loser with a serialization failure, and the store retries each loser against the committed winner. The document identity is the key, so the race is always over one row. Each call still runs on its own session, so the claim is not atomic with the change the handler applies, and a crash between the claim commit and the handler commit leaves the key claimed for work that never happened. See [Command Idempotency](../../policies/idempotency.md) for declaring keys and settling claims.

## Concurrency Conflicts as Refusals

`MartenConcurrencyRefusalClassifier` turns a Marten optimistic concurrency or event-stream version conflict into a denial refusal carrying `concurrency.conflict`. Register it once on the messaging builder with `UseFaultRefusalClassifier<MartenConcurrencyRefusalClassifier>()`, and a `TrySendAsync` call reports the conflict as a value instead of raising a storage exception that every application maps by hand.

The classifier recognizes `ConcurrencyException`, which covers the event-stream version conflict `EventStreamUnexpectedMaxEventIdException` through inheritance, and `ConcurrentUpdateException`, which is how Marten surfaces a serialization conflict the application resolves by re-reading. The commit fault usually arrives wrapped, so the classifier checks every reachable exception rather than the top one. Lock, usage, and constraint faults pass through untouched. The conflict is a denial rather than invalid input, because the message was well-formed and the state it was computed from is no longer current. The caller reloads and retries, and an HTTP boundary answers it with `409 Conflict`.

## Auditing with the Hash Chain

`MartenAuditTrail<TDocument>` stages a record for a successful mediation on the scoped session, so the record and the handler change commit together and roll back together. The audit completion handler runs at `Observability` priority and the unit-of-work commit runs at `UnitOfWork` priority, and handlers run in ascending priority order, so the writer always stages before the commit. The chain linker assigns the staged record its position after commit, in commit order.

A record for a denial, failure, cancellation, or invalid message cannot ride that transaction, because the unit of work rolls the session back on exactly those paths. Those records are staged on a short session of their own and saved at once, so a refusal or a fault is still recorded when the change it describes never commits, and the linker still positions them. Register one audit store per composition, because a second store throws `LiteBusConfigurationException`. `UseMartenStore()` records `MartenAuditRecord` mapped by `MartenAuditRecordMapper` and segmented by `MartenAuditRecordSegmenter` unless the chain configuration names its own mapper or segmenter.

With no chain configuration beyond `UseHashChain`, the chain stores `MartenAuditRecord` documents, segments them by `{category}/{year}/{tenant}` when a record carries a tenant and by `{category}/{year}` when it does not, with `uncategorized` for a record that carries no category, hashes them with the `sha256-v2` scheme, and cuts a checkpoint every 100 records. The default segmenter describes each segment with the record tenant and the `category` and `year` attributes, so listing, expiry, and erasure select segments without parsing keys. Segments open without a genesis document. Tenant segments written before tenant keys existed stay under their old `{category}/{year}` key, and tenant records written after the change open a new `{category}/{year}/{tenant}` segment, so verify, list, and expire both segment forms during the transition and records already written do not move.

A `MartenAuditSegmentHead` document per segment serializes appends. Its identity is the segment name, and it carries the last sequence number and hash, the document count, the last checkpoint, and the conditional-write version. Every linked append asserts the expected head version. A concurrent append fails with `AuditHeadConflictException`, and the linker retries against the winner, so two records never share a sequence number.

Resolve `IAuditChain` to operate on segments: `VerifyAsync` and `VerifyFromAsync` verify, `CutCheckpointAsync` cuts a checkpoint now, `ListSegmentsAsync` lists by filter, and `ExpireSegmentAsync` and `EraseAsync` delete. For a custom audit document, name the document, mapper, segmenter, and canonicalizer in the chain configuration.

```csharp
services.AddLiteBus(builder =>
{
    builder.AddAuditing(auditing => auditing
        .UseMartenStore()
        .UseHashChain(chain => chain
            .StoreAs<WorkspaceAuditDocument, WorkspaceAuditMapper>()
            .SegmentBy<WorkspaceAuditSegmenter>()));
});
```

Register the canonicalizer for the custom document in the application container, because the scheme registry resolves it per document type. An explicit `StoreAs` or `SegmentBy` call always wins over the store defaults, regardless of call order. See [Hash-Chained Audit Storage](../../policies/audit-hash-chain.md) for capture, segment operations, and custom documents, and [Audit Checkpoints and Anchors](audit-anchors.md) for publishing checkpoints outside the database.

## Saga Store

Select Marten saga storage inside `EnableSaga` on the inbox or the outbox builder. `MartenSagaStore` registers as a singleton `ISagaStore`, and every call opens its own short session from `IDocumentStore` and commits it before returning. `MartenSagaStoreOptions` carries no settings yet, so the configure action exists to keep the registration shape stable.

```csharp
inbox.EnableSaga(saga =>
{
    saga.DefineState<OrderSagaState>("order-workflow");
    saga.MapContract("orders.saga.advance", "order-workflow");
    saga.StartsWith<AdvanceOrderSagaCommand>("order-workflow", command => command.OrderId);
    saga.UseMarten();
});
```

Each saga instance is one `MartenSagaDocument` whose identity is the escaped composite of tenant, saga definition, and correlation, so the tenant participates in the key as it does in the relational saga stores. The document carries `UseOptimisticConcurrency`, and each Marten concurrency failure maps to `SagaConcurrencyException`. A stale expected version or a completed row is rejected before anything is stored. When the application pins its Marten schema instead of using auto-create, configure the document type with `options.Schema.For<MartenSagaDocument>()` in its Marten configuration. See [Sagas](../../durable-messaging/sagas.md) for correlation, state registration, and completion semantics.

## Projections

Select the Marten projection store inside `AddProjections`, beside the projection registrations. `MartenProjectionTransactionRunner` registers as a singleton `IProjectionTransactionRunner`, resolves the application-owned `IDocumentStore` and the messaging serializer, and `MartenProjectionStoreOptions` carries no settings yet.

```csharp
services.AddLiteBus(builder =>
{
    builder.AddProjections(projections =>
    {
        projections.UseMartenProjections();
        projections.RegisterFromAssembly(typeof(OrderBalanceProjection).Assembly);
    });
});
```

Each attempt opens its own lightweight session and commits before returning, so a projection failure never rolls back the business write that already committed. The deduplication marker and the read-model writes commit in one session. A redelivered event finds its marker and returns before anything is stored, and two concurrent deliveries contend on the marker insert with the loser returning as a duplicate. Rows are stored as `MartenProjectionDocument` with optimistic concurrency, a concurrent writer that commits first makes the loser fail with `ProjectionConcurrencyException`, and both projection kinds retry by reloading rows up to `ProjectionOptions.MaxConcurrencyRetries` retries. Monotonic version guards compare the incoming version against `MartenProjectionDocument.SourceVersion`, so an out-of-order retry never regresses newer state. Delete predicates are evaluated in memory against the read model, because deletion is an administrative path rather than the hot projection loop. See [Projections](../../policies/projections.md) for projection kinds, writes, and event identifiers.

## Tenant Sessions

`UseMartenTenantSessions()` registers `MartenTenantSessionFactory` as a child module of the command module, as a singleton. Handlers inject the factory and open sessions for the ambient tenant through it, for tenant-filtered reads. The factory reads the ambient execution identity and opens a lightweight session for its tenant, and `OpenQuerySession()` opens a read-only query session the same way. The static `ResolveTenantId` returns the ambient tenant for code that needs the identifier rather than a session. Without an ambient mediation, or outside any tenant, the factory opens a default session instead.

```csharp
public sealed class FulfillOrderCommandHandler : ICommandHandler<FulfillOrderCommand>
{
    private readonly MartenTenantSessionFactory _sessions;
    private readonly IDocumentSession _session;

    public FulfillOrderCommandHandler(MartenTenantSessionFactory sessions, IDocumentSession session)
    {
        _sessions = sessions;
        _session = session;
    }

    public async Task HandleAsync(FulfillOrderCommand command, CancellationToken cancellationToken = default)
    {
        using var readSession = _sessions.OpenQuerySession();
        var alreadyFulfilled = await readSession
            .Query<FulfillmentRecord>()
            .AnyAsync(record => record.OrderId == command.OrderId, cancellationToken)
            .ConfigureAwait(false);

        if (!alreadyFulfilled)
        {
            _session.Store(new FulfillmentRecord(command.OrderId));
        }
    }
}
```

Returned sessions sit outside the mediation unit of work. Each call opens a new lightweight session the caller owns and disposes, while command handlers commit through the scoped session the unit of work saves. Write through the scoped session and use the factory for tenant-filtered reads, because a write through a tenant session commits outside the mediation transaction and splits the unit of work.

Configure Marten for conjoined tenancy with `options.Policies.AllDocumentsAreMultiTenanted()` and no separate-database tenancy source. A source such as `options.MultiTenantedWithSingleServer(...)` keeps each tenant in its own database and disables the default tenant, so the default session the factory opens outside any tenant fails. On a store without tenancy, opening a tenant session fails in Marten rather than filtering silently, so a host missing the tenancy policy fails its first tenant-scoped mediation instead of reading across tenants. See [Tenancy](../../policies/tenancy.md) for where the ambient tenant comes from.

## Limits

Staged outbox rows are invisible until `SaveChangesAsync` commits. A concurrent insert of the same id or key that wins the race is absorbed by `ON CONFLICT DO NOTHING`, so the receipt then says `Enqueued` even though the other row was kept. Every enqueue performs one extra read for the idempotency lookup on a separate connection. Marten must target the same database as the outbox, the audit documents, the saga documents, and the projection rows. Marten assemblies are not strong-named.

Success audit records share the handler session and roll back with it, so stage them only through the completion-stage writer, which runs before the commit. Hash-chained appends serialize per segment through the segment head, which suits a compliance trail written at command volume and not a hot path that stages thousands of records per second into one segment. Tenant sessions filter only when Marten is configured for conjoined tenancy.

## Next

- [PostgreSQL Storage](postgresql.md) covers the relational outbox, inbox, saga, and audit stores behind the Marten outbox adapter.
- [Transactional Writes](../../durable-messaging/transactional-writes.md) covers the ambient transaction route the Marten outbox replaces.
- [Hash-Chained Audit Storage](../../policies/audit-hash-chain.md) covers segments, checkpoints, and verification over the Marten audit documents.
- [Sagas](../../durable-messaging/sagas.md) covers correlation and state registration for the Marten saga store.
