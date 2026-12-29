# Audit Checkpoints and Anchors

Audit anchors copy each checkpoint outside the audit database so tampering with the database cannot rewrite history. You publish each cut checkpoint to retained object storage, sign it with an independent time-stamping authority, or do both. Verification then compares the stored chain against the copy outside the database.

Prerequisites: [Hash-Chained Audit Storage](../../policies/audit-hash-chain.md) and [Auditing](../../policies/auditing.md).

## Why and When to Use

A hash chain proves that records in the audit database link to each other in order. Someone with write access to that database can still rewrite records and recompute the links. An anchor breaks that circle by holding a checkpoint copy, or an independent time proof for that checkpoint, in a place the audit database writer cannot change. When verification runs, the chain in the database must match the checkpoint outside it.

Choose an anchor when an auditor, a regulator, or a customer dispute will ask you to prove the order history after the fact. Skip an anchor only when the audit trail stays inside one trust boundary and no external party relies on it. An anchor holds the checkpoint, not the records, so retention and backup for the records themselves stay with your audit store choices in [SQLite Storage](sqlite.md), [Marten Storage](marten.md), and the other storage pages.

## Comparison

The S3 and Azure Blob packages publish each checkpoint to object storage and read the latest copy back as a verification comparison. The timestamping package signs each checkpoint with an RFC 3161 token. One publisher and the timestamp signer combine in one chain, so a checkpoint can carry both a retained external copy and an independent time proof.

| Aspect | S3 Object Lock | Azure Blob | RFC 3161 Authority |
| --- | --- | --- | --- |
| Package | `LiteBus.Auditing.Anchors.S3` | `LiteBus.Auditing.Anchors.AzureBlob` | `LiteBus.Auditing.Anchors.Timestamping` |
| Registration | `PublishCheckpointsToS3(...)` | `PublishCheckpointsToAzureBlob(...)` | `TimestampCheckpoints(...)` |
| Output | Retained object per checkpoint | Immutable blob per checkpoint | Token signature on checkpoint |
| Retention control | Object Lock mode and period | Immutability policy, legal hold | Pinned authority certificates |
| Verification read | Highest-sequence object per segment | Highest-sequence blob per segment | Stored token, no network call |

## Cut, Anchor, and Verify

The lifecycle runs in three steps for every segment. Configure the checkpoint policy, the publisher, and the signer on the hash chain builder, then let mediation volume cut checkpoints as records link.

1. Cut: the checkpoint policy cuts a checkpoint when its condition hits, and `CutCheckpointAsync` on `IAuditChain` cuts one now. The checkpoint records the segment, sequence, count, hash, scheme, and kind, and the lifecycle collects signatures from the signer chain.
2. Anchor: the publisher writes the checkpoint outside the audit database under its checkpoint identifier, and the timestamp signer posts the checkpoint hash to the authority and returns the token as one more signature. A signing failure throws `Rfc3161TimestampException` with the checkpoint context, so a lost timestamp surfaces instead of passing silently.
3. Verify: `VerifyAsync` and `VerifyFromAsync` recompute the segment links and hashes, compare the stored checkpoint against the anchor source copy for that segment, and check every signature on the checkpoint, including the timestamp token when one is present.

```csharp
using System.Security.Cryptography.X509Certificates;

services.AddLiteBus(builder => builder.AddAuditing(auditing => auditing
    .UseMartenStore()
    .UseHashChain(chain => chain
        .CheckpointWhen(CheckpointPolicies.EveryRecords(100))
        .PublishCheckpointsToS3(anchor =>
        {
            anchor.BucketName = "audit-checkpoints";
            anchor.KeyPrefix = "orders/";
            anchor.Region = "us-east-1";
            anchor.RetentionMode = S3CheckpointRetentionMode.Governance;
            anchor.RetentionPeriod = TimeSpan.FromDays(365);
        })
        .TimestampCheckpoints(new Rfc3161TimestampOptions(new Uri("https://tsa.example.com/tsa"))
        {
            TrustedSignerCertificates = [authorityCertificate]
        }))));
```

Swap `PublishCheckpointsToS3(...)` for `PublishCheckpointsToAzureBlob(...)` when the checkpoints belong in Azure Blob Storage. Publishing registers the publisher and source types on the chain and an anchor module as a child of the auditing module, so the container constructs the publisher and source with their settings and client. Calling a publisher registration twice registers the anchor once and keeps the first settings.

| Step | Required or optional | Failure mode if omitted |
| --- | --- | --- |
| Hash chain audit store | Required | No checkpoints exist to anchor |
| One checkpoint publisher | Required for an external copy | Checkpoints stay inside the audit database only |
| Bucket or container retention | Required when retention is set | Retained writes are rejected or carry no protection |
| Timestamp authority | Optional | Checkpoints carry no independent time proof |
| Pinned authority certificate | Optional | Verification accepts any valid signer signature |

## S3 Object Lock

`LiteBus.Auditing.Anchors.S3` writes one retained object per checkpoint identifier through `S3CheckpointPublisher`, and `S3CheckpointSource` reads back the highest-sequence checkpoint per segment. Use it when the checkpoint copies must survive the database they describe under Object Lock retention, in AWS S3 or an S3-compatible store.

| Setting | Default | Role |
| --- | --- | --- |
| `BucketName` | Required | Bucket holding checkpoint objects |
| `KeyPrefix` | Empty | Prefix checkpoints are written under |
| `Region` | `null` | AWS region, resolved from the environment when unset |
| `ServiceUrl` | `null` | S3-compatible endpoint, takes precedence over region |
| `AccessKey`, `SecretKey` | `null` | Explicit credentials, or neither for SDK credentials |
| `ForcePathStyle` | `false` | Path-style addressing for compatible stores |
| `RetentionMode`, `RetentionPeriod` | `null` | Object Lock mode and protection duration |

The bucket is created with the first published checkpoint. Each checkpoint is stored as C2SP transparency-log checkpoint text, so witnesses, timestamping authorities, and generic verifiers consume anchors without LiteBus code. The object key carries the segment, the sequence, and the checkpoint identifier with the checkpoint suffix. Identical republish writes the same deterministic bytes to the same key and succeeds.

`GetLatestAsync` lists the escaped segment prefix, parses every checkpoint object, and returns the highest sequence with object-key tie-break. Objects without the checkpoint suffix are skipped as foreign files. An unreadable anchor object throws `S3CheckpointAnchorException`. A missing bucket or an empty segment reads as `null`, and storage input and output failures propagate for the verifier to report as unreachable, separate from a source that disagrees. The `auditing.anchor.s3.connectivity` probe reports a missing bucket as degraded, because the publisher creates it with the first checkpoint, and an unreachable bucket as unhealthy.

The bucket, its region, and any bucket-level retention lock are deployment concerns owned by the application and its infrastructure. Buckets the package creates carry Object Lock when a retention mode is configured, and a bucket provisioned without it rejects retained writes. The package writes bytes only and provisions no retention policy beyond the per-object retention. There is no legal-hold setting, because retention mode and period are the only retention controls. Object Lock versioning preserves the original bytes, so verification fails loudly against a replaced object rather than reading the replacement.

## Azure Blob Immutability

`LiteBus.Auditing.Anchors.AzureBlob` writes one write-once blob per checkpoint identifier through `AzureBlobCheckpointPublisher`, applies retention after the write, and `AzureBlobCheckpointSource` reads back the highest-sequence checkpoint per segment. Use it when the checkpoint copies must survive the database they describe under immutability policies or a legal hold.

| Setting | Default | Role |
| --- | --- | --- |
| `ConnectionString` | Required | Connection string for the blob service client |
| `ContainerName` | Required | Container holding checkpoint blobs |
| `BlobNamePrefix` | Empty | Prefix checkpoints are written under |
| `ImmutabilityRetention` | `null` | Duration an unlocked policy protects each blob |
| `LegalHold` | `false` | Legal hold on every published blob until cleared |

The container is created with the first published checkpoint. Each blob holds JSON with every checkpoint field, covering identifier, segment, sequence, count, hash, scheme, kind, label, and signatures. Blobs are write-once per checkpoint identifier. A republish with identical bytes succeeds, and a republish with different bytes under the same identifier throws `AzureBlobCheckpointAnchorException` naming the checkpoint and the blob.

`GetLatestAsync` reads back the highest-sequence checkpoint per segment. An unreadable checkpoint blob fails the read instead of being skipped, while blobs without the checkpoint suffix are ignored as foreign files. Storage input and output failures propagate for the verifier to report as unreachable, separate from a source that disagrees, and a missing checkpoint reads as `null`. The `auditing.anchor.azure_blob.connectivity` probe reports a missing container as degraded, because the publisher creates it with the first checkpoint, and an unreachable container as unhealthy.

The container, its redundancy, and any container-level retention lock are deployment concerns owned by the application and its infrastructure, and the package writes bytes only. The immutability policy is always unlocked, so its expiry can still be extended. A locked policy cannot be shortened or removed, which belongs to container-level compliance configuration rather than a per-checkpoint publisher. Azurite does not implement immutability policies or legal holds, so leave both unset in tests that run against it.

## RFC 3161 Time-Stamping Authority

`LiteBus.Auditing.Anchors.Timestamping` signs audit checkpoints with time-stamp tokens from an RFC 3161 time-stamping authority. `Rfc3161CheckpointSigner` posts the checkpoint hash to the authority and returns the issued token as one more checkpoint signature, so independent time proof sits beside the log signature and witness cosignatures. Use it when a checkpoint must prove when an independent authority saw the hash, in addition to what the chain held.

```csharp
services.AddLiteBus(builder => builder.AddAuditing(auditing => auditing
    .UseMartenStore()
    .UseHashChain(chain => chain
        .TimestampCheckpoints(new Uri("https://tsa.example.com/tsa")))));
```

`TimestampCheckpoints` registers `Rfc3161CheckpointSigner`, which reads the authority from `Rfc3161TimestampOptions`. The authority must be an absolute HTTP or HTTPS URI, and anything else fails composition. Registering twice with the same options adds the signer once. Registering twice with different options fails composition with `LiteBusConfigurationException` and names both authorities.

| Setting | Default | Role |
| --- | --- | --- |
| `Authority` | Required | Authority timestamp queries are posted to |
| `HashAlgorithm` | SHA-256 | Algorithm naming the checkpoint digest in requests |
| `RequestSignerCertificates` | `true` | Authority includes its signing certificate in tokens |
| `Timeout` | 30 seconds | How long a timestamp request waits, must be positive |
| `TrustedSignerCertificates` | Empty | Pinned authority certificates, byte-for-byte comparison |

Signing posts an `Rfc3161TimestampRequest` for the checkpoint hash bytes with a random nonce to the configured authority, and returns the issued token as an `AuditCheckpointSignature` under the `rfc3161` scheme. The signature value is the Base64 encoding of the DER-encoded token, and the checkpoint lifecycle collects it with the other signatures. A signing failure throws `Rfc3161TimestampException` with the checkpoint context and the transport or protocol cause.

Verification decodes the stored token and checks that it covers the checkpoint hash, with no network call, under the configured `HashAlgorithm`, which must stay the same between signing and verification. With no pinned certificates, verification accepts any signer whose signature is valid and covers the hash. With `TrustedSignerCertificates` pinned, the token signer must match one pinned certificate byte for byte, and verification reports a token signed by anyone else as invalid. Pin the authority certificate your regulator or contract names, and load it from your deployment configuration into the options at registration.

```csharp
var timestampOptions = new Rfc3161TimestampOptions(new Uri("https://tsa.example.com/tsa"))
{
    TrustedSignerCertificates = [authorityCertificate]
};
```

Set `RequestSignerCertificates` to `false` only for authorities whose policy forbids including the signing certificate. Verification then needs the authority certificate in `TrustedSignerCertificates` to identify the signer. Chain building and trust policy stay with the application, because LiteBus does not own timestamping authorities. An application that needs proxying, authentication headers, or handler lifetime tuning passes its own `HttpClient` to the signer. Otherwise the signer keeps one client for its own lifetime. The signer is thread-safe, because the options are immutable once constructed and the client is shared across calls.

## Verification Outcomes

| Outcome | Meaning | Action |
| --- | --- | --- |
| Match | Chain and anchor copy agree | Keep the checkpoint and continue |
| Source disagrees | Anchor copy differs from the chain | Treat the segment as broken and investigate |
| Unreachable | Anchor storage cannot be read | Restore access and verify again |
| Invalid timestamp | Token signer is not pinned or trusted | Pin the authority certificate and re-verify |

## Next

- [Hash-Chained Audit Storage](../../policies/audit-hash-chain.md) covers checkpoint cutting, publication, and the signature list the anchors consume.
- [Auditing](../../policies/auditing.md) covers capture, declarations, and segment operations behind the checkpoints.
- [Marten Storage](marten.md) covers the Marten audit store the examples anchor.
- [SQLite Storage](sqlite.md) covers the SQLite audit store for single-host deployments.
