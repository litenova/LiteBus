# Hash-Chained Audit Storage

Hash chaining makes each audit record depend on the record before it, so edits and deletions break verification. You enable the chain on an audit store, and LiteBus assigns each record a sequence number and a hash over its own content plus the previous record hash.

Prerequisites: [Auditing](auditing.md). Read [Audit Checkpoints and Anchors](../integrations/storage/audit-anchors.md) before you publish checkpoints outside the store.

## Why and When to Use

A plain audit table proves nothing against anyone who can edit the table. An editor can change a denial into a success, delete the record of a refund override, or reorder two records, and the remaining rows still look ordinary. Hash chaining closes that gap inside one segment: each stored document carries `Segment`, `Sequence` starting at one, `PreviousHash`, `Hash`, and `HashScheme`. Altering a record breaks its own hash. Recomputing that hash breaks the link the next record carries, because the next record stores the old hash as its previous hash. Verification reports the first altered position at the latest.

Each segment holds one linear chain, and segments are independent. LiteBus chains whole segments instead of building a Merkle tree, because an in-database trail verifies whole segments and anchors them with checkpoints. Inclusion proofs serve public logs with untrusted readers, which is a different job. Segmentation also gives retention a unit it can expire and erasure a unit it can delete while the remaining segments still verify.

You enable the chain when audit evidence must survive scrutiny by someone other than the team that operates the database: payment refunds, tenant data exports, operator overrides, and erasure proofs. You do not enable the chain expecting it to defeat an attacker who controls the whole database and every anchor you publish to. Rewriting a whole suffix and recomputing every hash passes internal verification. Anchoring checkpoints outside the store is the control for that case, and this page covers it under [Anchor Checkpoints Outside the Store](#anchor-checkpoints-outside-the-store).

## Enable the Chain on an Audit Store

Call `UseHashChain` on the auditing builder together with one audit store. Without `UseHashChain`, auditing writes plain records with no sequence numbers and no hashes. With it, every piece has a default, so a chain that needs nothing special writes no further code: `sha256-v2` framing, a checkpoint every 100 records, and an `Unlinked` break reported past five minutes. Register one audit store per composition, because registering a second store throws `LiteBusConfigurationException`:

```csharp
builder.Services.AddLiteBus(liteBus =>
{
    liteBus.AddAuditing(auditing => auditing
        .ForCommands()
        .Capture(AuditCapture.WithChange())
        .UseMartenStore()
        .UseHashChain(chain => chain
            .CheckpointStaleAfter(TimeSpan.FromDays(1))));
});
```

The four persistent audit stores register the same way, each with its own configuration. PostgreSQL takes a configuration action with `UseConnectionString(connectionString)` or `UseDataSource(dataSource)`. Entity Framework Core takes your context type, `UseEntityFrameworkCoreStore<OrdersDbContext>()`. SQLite takes a configuration action with `UseConnectionString("Data Source=audit.db")`, `UseConnectionFactory(factory)`, or `UseConnection(connection)`. Pair any of them with the same `UseHashChain` call shown above.

`UseInMemoryStore<TDocument>()` registers the in-memory store for tests. It never joins the business transaction, so composition selects `AfterCommitThroughOutbox` capture for a requested `WithChange` capture and reports the choice in the composition model.

The composition model reports the requested and effective capture, the selection reason, the linking mode, and every chain piece under the `auditing` section. Read it after a store change, because a forced capture change is visible there and nowhere else.

## Segmentation: One Chain Per Category, Year, and Tenant

The default segmenter on every persistent store assigns a record with a tenant to `{category}/{year}/{tenant}`, so one tenant never shares a segment with another. A record without a tenant lands in `{category}/{year}`. A record without a category lands in the `uncategorized` segment for its year, so the segment key is never blank. Segments open without a genesis document. The segment head stores the tenant and the `category` and `year` attributes, so listing, expiry, and erasure select segments without parsing keys.

Segment by category, year, and tenant because retention and erasure act on whole segments. A request to erase one tenant deletes that tenant's segments and leaves every other chain intact. A retention job expires the 2024 money segments and keeps the 2026 segments verifiable. A single segment for all records would force both jobs to rewrite history instead of removing whole chains.

Replace the segmenter when your retention unit differs from category and year, such as a workspace with its own retention class:

```csharp
public sealed class WorkspaceAuditSegmenter : IAuditSegmenter<WorkspaceAuditDocument>
{
    public string SegmentOf(WorkspaceAuditDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);

        return string.Concat(
            document.Workspace,
            "/",
            document.OccurredAt.Year.ToString(CultureInfo.InvariantCulture));
    }

    public WorkspaceAuditDocument? CreateGenesis(string segment, WorkspaceAuditDocument first)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(segment);
        ArgumentNullException.ThrowIfNull(first);

        return null;
    }
}
```

Register it with `SegmentBy<WorkspaceAuditSegmenter>()` on the chain builder. Returning a document from `CreateGenesis` opens each new segment with a genesis record at sequence one. Returning null opens segments without one. Override `DescribeSegment` when listing, expiry, or erasure must select segments by tenant or attribute without parsing keys; the default records only the key. A segmenter that needs no genesis document and no head metadata can be a delegate instead: `SegmentBy<WorkspaceAuditDocument>(document => document.Workspace)`.

## Store Your Own Document Type

An application whose audit model carries fields LiteBus does not know, such as a workspace or a refusal code, stores its own document type. The type implements `IAuditChainDocument`, and the chain writer fills the chain fields when it appends:

| Field | Filled by |
| --- | --- |
| `Segment` | The segmenter, at append time |
| `Sequence` | The chain writer, starting at one per segment |
| `PreviousHash` | The chain writer, null for the first record |
| `Hash` | The chain writer, from the active scheme |
| `HashScheme` | The chain writer, the scheme that wrote the record |

Map `AuditRecord` to your document with an `IAuditRecordMapper<TDocument>`, and register the pair with `StoreAs<TDocument, TMapper>()`. A mapper that needs no services derives from `AuditRecordMapper<TDocument>` and implements only the synchronous `Map`. A mapper that needs services, such as pseudonymizing the actor, implements `MapAsync` directly and resolves from the mediation scope. Store every document under `record.Id`. LiteBus assigns a time-ordered version 7 identifier, so the mapper keeps time order without stamping its own, and a redelivered record overwrites instead of storing twice.

`AuditMappingContext.Features` holds the session the record is written on, so a row the mapper writes through it commits or rolls back with the record. The feature type is the store session: `IDocumentSession` for Marten, `DbContext` for Entity Framework Core, `NpgsqlConnection` and `NpgsqlTransaction` for PostgreSQL, and `SqliteConnection` and `SqliteTransaction` for SQLite. On the success path that session is the business session. On the out-of-band path for denials and failures it is the record's own short session, so a pseudonym created for a denied command survives the rollback with the denial record.

## Hash Framing and Scheme Changes

Under `sha256-v2`, the default scheme, the link rule hashes a length-prefixed frame plus the canonical business bytes. The frame carries the scheme name, the segment, the sequence, and the previous hash, each length-prefixed, followed by the canonical bytes, and `Sha256AuditHasher` hashes the result. The length prefixes keep every field boundary unambiguous. A missing previous hash uses a four-byte marker distinct from an empty hash, so a first record cannot collide with a record carrying an empty previous hash. The canonicalizer produces the exact business bytes and leaves the chain fields out under `sha256-v2`, because the frame binds them. It must exclude `Hash` and stay deterministic: the same document always yields the same bytes.

Each record stores the name of the scheme it was written with, and verification picks the scheme per record. A chain therefore moves to a new scheme without rewriting history: new records carry the new name, old records keep theirs, and both verify. `sha256-v1` keeps verifying for records written before framing existed, and records written before schemes existed carry no name and verify under `sha256-v1`. Two different schemes sharing one name fail composition, because verification could not tell them apart. Defining a name twice with the same hasher and link rule instances is a no-op. A composition self-test proves the write scheme binds the chain position into every hash, so a misbound scheme fails composition instead of reaching runtime.

Bind hashes to a secret when a stored hash alone must not let an outsider forge a record. Define your own scheme with `AddScheme` and write with it through `UseScheme`. `HmacSha256AuditHasher` takes a fixed key or a provider that returns the current key per operation, so a rotation takes effect without a restart. A rotation that must not change how old records verify is a new scheme name:

```csharp
public sealed class AuditKeyProvider
{
    private readonly ISecretStore _secrets;

    public AuditKeyProvider(ISecretStore secrets) => _secrets = secrets;

    public ValueTask<byte[]> GetAuditKeyAsync(CancellationToken cancellationToken) =>
        _secrets.GetAuditKeyAsync(cancellationToken);
}

liteBus.AddAuditing(auditing => auditing
    .ForCommands()
    .UseMartenStore()
    .UseHashChain(chain => chain
        .AddScheme("hmac-sha256-2026", new HmacSha256AuditHasher(keyProvider.GetAuditKeyAsync))
        .UseScheme("hmac-sha256-2026")));
```

## Link Records and Sweep Pending Records

Linking assigns the chain position: sequence, previous hash, and hash. It applies only with the chain on, and composition rejects an invalid capture and link pair with a `LiteBusConfigurationException`. The default pair is `WithChange` capture with `AfterCommit` linking:

| Linking | Behavior | Cost |
| --- | --- | --- |
| `AuditLink.AfterCommit` | Records commit unlinked; a linker assigns positions in commit order after commit | No contention on the business path |
| `AuditLink.InTransaction` | The segment head updates inside the business transaction | Every audited command contends on one row |
| `AuditLink.AtWrite` | Whoever writes the record links it in its own transaction | Suits a separate audit system |

`WithChange` allows `AfterCommit` (the default) and `InTransaction`. `AfterCommitThroughOutbox` and `BeforeAndOutcome` always link `AtWrite`. Choose `InTransaction` only where segment-head contention is acceptable, because every audited command in a segment updates the same head row inside its business transaction.

Out-of-band records, such as denials and failures, and records left behind by a crash wait for a sweep in `AfterCommit` mode. Verification reports an `Unlinked` break past the configured age, five minutes by default (`AuditHashChainOptions.DefaultUnlinkedAfter`, changed with `UnlinkedAfter(age)`). The sweep runs on `AuditLinkSweepHostOptions`: enabled by default, one pass per minute, linking records staged over a minute ago. A product whose web host and worker host compose the same modules turns the loop off in every host but one with `ConfigureLinkSweep(sweep => sweep.Enabled = false)`. The composition model shows the switch as `linkSweepEnabled`.

Resolve `IAuditLinker` in a maintenance job or a deterministic test with background services disabled to link pending records explicitly:

```csharp
var linker = provider.GetRequiredService<IAuditLinker>();

await linker.LinkPendingAsync("money/2026", cancellationToken).ConfigureAwait(false);

var linked = await linker.SweepAsync(TimeSpan.Zero, cancellationToken).ConfigureAwait(false);
```

`LinkPendingAsync(segment)` links every pending record of one segment in commit order. `SweepAsync(olderThan)` links pending records across all segments that waited longer than the age, and returns the count. Pass `TimeSpan.Zero` to link every pending record now.

## Cut Checkpoints on a Policy

A checkpoint anchors the position and hash a segment reached. The chain asks its checkpoint policy after every append, and asks a time-based policy on a schedule as well, so a quiet segment still gets its checkpoint. Set the policy with `CheckpointWhen` on the chain builder. The default is `CheckpointPolicies.EveryRecords(100)`:

| Policy | Due when |
| --- | --- |
| `Never()` | Never; only explicit cuts produce checkpoints |
| `EveryRecords(count, label)` | The segment advanced `count` sequences past its last checkpoint |
| `Every(interval, label)` | The segment holds records and `interval` passed since the last checkpoint |
| `Any(policies)` | Any of the given policies is due |
| `OnSchedule(schedule, label)` | The schedule reached its next occurrence |
| `DailyAt(time, zone, label)` / `WeeklyOn(day, time, zone, label)` | Once a day or week at a fixed local time, defaulting to UTC |
| `DailyInTenantZone(time, label)` / `WeeklyInTenantZone(day, time, label)` | Fixed local time read in each tenant zone at decision time |

Every factory takes an optional label, stored on the checkpoint a due cut produces and passed to each signer and publisher, so each can switch on it. The calendar factories default the label to their rhythm (`daily`, `weekly`). A combined `Any` policy carries no label of its own. The tenant-zone factories read the tenant from the segment head and the zone from the registered `ITenantMetadataProvider` when the policy decides, so a tenant zone change needs no restart. A tenant whose metadata names no zone reads as UTC. A pass with no provider fails with `AuditConfigurationException`, logged per segment, instead of reading every tenant as UTC.

A cron expression is a schedule. The `LiteBus.Commands.Recurring.Schedules.Cron` package adapts cron expressions to the shared schedule contract, so a checkpoint policy can cut on a cron rhythm without the auditing packages taking a cron dependency:

```csharp
liteBus.AddAuditing(auditing => auditing
    .ForCommands()
    .UseMartenStore()
    .UseHashChain(chain => chain
        .CheckpointWhen(CheckpointPolicies.OnSchedule(
            CronSchedules.FromExpression("0 2 * * *"), "nightly-close"))));
```

Combine a record count with a daily cut when a segment must checkpoint on volume and on time:

```csharp
liteBus.AddAuditing(auditing => auditing
    .ForCommands()
    .UseMartenStore()
    .UseHashChain(chain => chain
        .CheckpointWhen(CheckpointPolicies.Any(
            CheckpointPolicies.EveryRecords(100),
            CheckpointPolicies.DailyAt(new TimeOnly(2, 0)))));
```

An application with its own rhythm implements `ICheckpointPolicy` over `AuditCheckpointCandidate`. A policy that reads services overrides `IsDueAsync`; the synchronous `IsDue` stays for callers that evaluate without input and output. `AuditCheckpointCandidate.Services` carries the scope of the deciding pass.

A checkpoint is cut, stored as `Pending`, signed, and then published from a background retrier. Publication never runs inside an append. A failed attempt stays pending with the attempt count increased and the error recorded, and `ListUnpublishedCheckpointsAsync` lists what still waits. The checkpoint identity stays stable across retries, so anchors never diverge. The retrier runs on `CheckpointPublishHostOptions`: one pass per minute, waiting with backoff after a failed pass. Turn it off outside the publishing host with `ConfigureCheckpointPublishing(publishing => publishing.Enabled = false)`. The composition model shows that switch as `checkpointPublishingEnabled`. Explicit cuts, expiry, and verification still work in every host.

Cut a checkpoint now, outside the policy, with `CutCheckpointAsync(segment)` or `CutCheckpointAsync(segment, label)`. An application that cuts on its own rhythm passes `CheckpointPolicies.Never()` and labels each explicit cut the way a policy would, such as `manual` for an operator cut:

```csharp
var chain = provider.GetRequiredService<IAuditChain>();
var checkpoint = await chain.CutCheckpointAsync("money/2026", "manual", cancellationToken).ConfigureAwait(false);
```

| Field | Holds |
| --- | --- |
| `Id` | Checkpoint identifier, stable across publish retries |
| `Segment` | The segment the checkpoint covers |
| `Sequence` | Sequence of the last document the checkpoint covers |
| `Count` | Documents in the segment at the checkpoint; proves coverage |
| `Hash` | Hash of the document at `Sequence` |
| `HashScheme` | Scheme that document was written with |
| `Kind` | `Regular` while open, `Final` for an expired segment |
| `CreatedAt` | When the checkpoint was cut |
| `Label` | Free-form rhythm label, or null |
| `Signatures` | Every signature over the checkpoint |
| `PublishState` | `Pending` until published, then `Published` |

The count proves coverage: records 1 through N are all present, not links between survivors. Verification compares the segment against the latest checkpoint it finds, so a missing record before the head fails the count comparison even when the remaining links agree.

## Anchor Checkpoints Outside the Store

Internal consistency cannot catch an attacker who rewrites a whole suffix and recomputes every hash. Published checkpoints close that gap, because the rewrite would also have to change a copy stored somewhere the attacker does not control. Where a checkpoint goes is your decision. Register a publisher with `PublishCheckpointsTo<TPublisher>()`, a signer with `SignCheckpointsWith<TSigner>()`, and an extra verification source with `VerifyAgainst<TSource>()`. Every registered signer signs every checkpoint, so a log signature, a timestamp, and witness cosignatures coexist. Every registered publisher receives every checkpoint. Registering the same signer, publisher, or source twice is a no-op.

LiteBus ships three anchors. Each publishes every cut checkpoint and reads it back as a verification source, except the timestamp signer, which adds a signature instead of a copy. See [Audit Checkpoints and Anchors](../integrations/storage/audit-anchors.md) for registration, options, and retention rules:

| Anchor | Package | Registration |
| --- | --- | --- |
| S3-compatible object storage with Object Lock | `LiteBus.Auditing.Anchors.S3` | `PublishCheckpointsToS3` |
| Azure Blob Storage with immutability policies | `LiteBus.Auditing.Anchors.AzureBlob` | `PublishCheckpointsToAzureBlob` |
| RFC 3161 timestamping authority | `LiteBus.Auditing.Anchors.Timestamping` | `TimestampCheckpoints(authority)` |

The S3 anchor stores C2SP checkpoint text, so generic verifiers read anchors without LiteBus code. Checkpoints render in the C2SP `tlog-checkpoint` signed-note shape: the origin line carries the segment, the tree size carries the covered count, and the root hash carries the checkpoint hash. Each signature renders as one signed-note line. LiteBus fields the shape has no room for travel as extension lines a generic verifier ignores. The RFC 3161 signer posts the checkpoint hash to the authority and stores the issued token under the `rfc3161` scheme beside the log signature.

## Verify a Segment

Resolve `IAuditChain` and verify a segment, then read the comparison against its checkpoints:

```csharp
var chain = provider.GetRequiredService<IAuditChain>();
var verification = await chain.VerifyAsync("money/2026", cancellationToken).ConfigureAwait(false);

if (!verification.IsChainIntact)
{
    foreach (var item in verification.Breaks)
    {
        Console.WriteLine($"Sequence {item.Sequence}: {item.Kind}: {item.Detail}");
    }

    return;
}

foreach (var comparison in verification.Comparisons)
{
    Console.WriteLine($"{comparison.SourceName}: hash {comparison.HashMatches}, count {comparison.CountMatches}.");
}
```

Verification streams records by pages, so a large segment verifies without loading it whole. `VerifyAsync` reports every break with its sequence and reason, not only the first. Read `IsChainIntact` for a tamper alarm: it is false only when a break reports that the chain or a checkpoint was altered. Read `IsIntact` when coverage must also be current, because a coverage break such as a missing checkpoint makes `IsIntact` false while `IsChainIntact` stays true. A monitor of the checkpoint loop reads the coverage breaks. An unreachable anchor source is reported in `Comparisons` with `SourceUnreachable` set, as a coverage break separate from a source that disagrees: the chain stays intact, and the gap stays visible.

`VerifyFromAsync(segment, checkpointId)` reads the checkpoint with that identifier from the store and checks only the records after it, which is how a nightly job verifies from its last checkpoint instead of re-reading the segment from its first record. It trusts the stored checkpoint. The comparison against each registered anchor is what proves the stored checkpoint matches what was published, so run a full `VerifyAsync` periodically even when the nightly job uses `VerifyFromAsync`.

| Break kind | Category | Meaning |
| --- | --- | --- |
| `Gap`, `Duplicate` | Integrity | A sequence is missing, repeated, or out of order |
| `PreviousHashMismatch`, `HashMismatch` | Integrity | A stored hash disagrees with the recomputed hash |
| `UnknownHashScheme` | Integrity | A record names a scheme the chain does not accept |
| `CheckpointHashMismatch`, `CheckpointCountMismatch` | Integrity | The segment disagrees with the latest checkpoint |
| `CheckpointSignatureInvalid` | Integrity | The latest checkpoint signature is missing or invalid |
| `CheckpointMissing`, `CheckpointStale`, `CheckpointUnpublished` | Coverage | A checkpoint is absent, old, or still unpublished |
| `Unlinked` | Coverage | A staged record stayed unlinked past the configured age |
| `CheckpointSourceUnreachable` | Coverage | An anchor source could not be reached for comparison |

`AuditChainVerification` also carries `RecordCount`, `HeadSequence`, `HeadHash`, `LatestCheckpoint`, `MatchesLatestCheckpoint`, and `CheckpointSignatureValid`. `MatchesLatestCheckpoint` is null when no checkpoint exists, and `CheckpointSignatureValid` is null when no signer is configured or no checkpoint exists. A segment under 100 records with the default policy, or one opened today under a daily policy, holds no checkpoint and verifies intact, because the verifier asks the policy with the segment head before reporting `CheckpointMissing`.

## Expire Segments and Erase Tenant Data

Expiry and erasure are different legal acts. Expiry keeps a final checkpoint proving what a removed segment held. Erasure leaves nothing identifying, including anchors that describe the data. A GDPR erasure request for one tenant selects that tenant's segments by filter, while expiry of a retention period selects whole segments by age.

Retention deletes whole expired segments. `ExpireSegmentAsync(segment)` cuts a `Final` checkpoint, then deletes every document of the segment and marks the head expired, so the remaining segments still verify:

```csharp
var chain = provider.GetRequiredService<IAuditChain>();
var final = await chain.ExpireSegmentAsync("money/2024", cancellationToken).ConfigureAwait(false);
```

Expiring an empty segment throws `InvalidOperationException`, because nothing exists to anchor. A second call returns the stored final checkpoint instead of cutting another one, and a call after an attempt that stopped part-way reuses the final checkpoint that attempt stored, because a segment's final checkpoint identifier derives from the segment. A retention job stays safe to retry. Appending to an expired segment throws `InvalidOperationException`.

Erasure deletes the records, heads, and stored checkpoints matching an `AuditSegmentFilter`, and publishes nothing by default:

```csharp
var erased = await chain.EraseAsync(
    new AuditSegmentFilter(TenantId: "workspace-a"),
    "workspace closed",
    cancellationToken).ConfigureAwait(false);
```

The filter selects by one tenant, required attribute values, segments opened before an instant, and whether expired segments are included. `ListSegmentsAsync(filter)` lists the matching segments the same way. Turn on `PublishErasureNotices()` when a product must prove an erasure happened: every registered `IErasureNoticePublisher` receives one `AuditErasureNotice` per erased segment, naming the segment, the document count it held, the reason, and when it was erased. A notice carries no hash, because a hash would anchor exactly what must go. A publisher that throws fails the erasure it was called from, so a lost notice surfaces instead of passing silently.

The command that erases a scope is usually audited itself, and its own success record must not land in the scope it erases. A record staged in the business session maps to the same tenant and would open a fresh segment for the erased tenant. Route the erasing command record to a segment outside the erased scope in your segmenter, such as a platform erasure log:

```csharp
public string SegmentOf(WorkspaceAuditDocument document) =>
    document.Action == "workspaces.erase-trail"
        ? $"platform-erasure-log/{document.OccurredAt.Year}"
        : $"{document.Workspace}/{document.OccurredAt.Year}";
```

LiteBus does not own the retention law, the erasure request, or anchors outside its own store. It deletes what its own store holds and proves what an expired segment held. The authority, the keys, and the decision stay yours.

## Compare the Audit Stores

Every store ships the same chain operations through `IAuditChain`, so operational code verifies, anchors, lists, expires, and erases segments the same way on every store. The stores differ in how the trail stages a record on the business session and how the chain store opens its own short-lived session or connection:

| Store | Registration | Trail stages success on | Chain store opens |
| --- | --- | --- | --- |
| Marten | `UseMartenStore()` | Scoped `IDocumentSession` | Lightweight session from `IDocumentStore` |
| PostgreSQL | `UsePostgreSqlStore(configure)` | Scope transaction, or own connection | Pooled connection from the audit data source |
| Entity Framework Core | `UseEntityFrameworkCoreStore<TContext>()` | Scoped `IAuditDbContext` | Context from `IAuditDbContextFactory` |
| SQLite | `UseSqliteStore(configure)` | Scope transaction, or own connection | Connection from the configured factory |

The chain store is a singleton. The linker, the checkpoint lifecycle, the verifier, the segment manager, and the two background loops share it, and it opens a short session, context, or connection for every operation. The trail is scoped. It stages a successful record on the business session of that mediation, and it writes a denial, failure, or cancellation on a short session of its own. Neither part holds a session longer than one operation, so a host with Development container validation starts with any store.

For Entity Framework Core, register your context with `AddDbContextFactory<TContext>()` and map the audit tables from `OnModelCreating`. The store registers `IAuditDbContext` as the scoped context and `IAuditDbContextFactory` over `IDbContextFactory<TContext>` as default ports, and an explicit registration of either port wins. For PostgreSQL and SQLite, staging joins the ambient business transaction through the transaction provider registered in the scope when one exists, and otherwise uses its own connection. Change the stored document, mapper, segmenter, or canonicalizer only through `StoreAs`, `SegmentBy`, and container registrations. An explicit `StoreAs` or `SegmentBy` call always wins over the store defaults, regardless of call order.

## Next

- [Auditing](auditing.md) -- declare positions, capture modes, actor resolution, and the record shape.
- [Audit Checkpoints and Anchors](../integrations/storage/audit-anchors.md) -- publish checkpoints to S3, Azure Blob Storage, and RFC 3161 timestamping.
- [Storage Adapters](../integrations/storage/README.md) -- the audit stores and the storage packages behind them.
