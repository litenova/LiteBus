# Security, Encryption, and Tenancy

Security settings protect durable payloads at rest and scope processor leases and routing by tenant. The core libraries define the contracts, and your application supplies key material, tenant values, and routing destinations.

Prerequisites: a composed inbox or outbox module. See [Tenancy](../policies/tenancy.md) for mediation tenant guards and [Authorization](../policies/authorization.md) for policy checks.

## Why and When to Use

Order and payment payloads often carry personal data, pricing, and fulfillment addresses that must not sit in a store table in plaintext. Encryption keeps the payload body opaque at rest while contract name and version stay readable for leasing and routing. Tenant scoping keeps one customer's orders from filling another customer's batches and from publishing to the wrong destination. Enable encryption and tenant isolation when payloads or tenants cross a trust boundary, and keep both off in single-tenant local samples where the store stays on your own machine.

## Payload Encryption Per Axis

Register an encryptor per axis, because inbox writers and dispatchers resolve `IInboxPayloadProtector` while the outbox resolves `IOutboxPayloadProtector`, and the two keys stay independent. `IPayloadEncryptor.EncryptAsync` runs before a store write and `DecryptAsync` runs after a store read, before deserialization. Contract name and version remain plaintext in inbox and outbox tables so leasing, routing, and diagnostics keep working while payload bodies stay protected.

The compiled example encrypts with AES-GCM and binds each ciphertext to its durable metadata as associated data:

<!-- snippet-source: samples/LiteBus.Samples.Documentation/Operations/AesGcmPayloadEncryptor.cs#aes-gcm-payload-encryptor -->
```csharp
public sealed class AesGcmPayloadEncryptor : IContextualPayloadEncryptor
{
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private readonly byte[] _key;

    public AesGcmPayloadEncryptor(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length is not (16 or 24 or 32))
            throw new ArgumentException("AES-GCM requires a 128-, 192-, or 256-bit key.", nameof(key));

        _key = (byte[]) key.Clone();
    }

    public Task<string> EncryptAsync(string plaintext, CancellationToken cancellationToken = default)
        => Task.FromResult(Protect(plaintext, associatedData: ReadOnlySpan<byte>.Empty));

    public Task<string> DecryptAsync(string ciphertext, CancellationToken cancellationToken = default)
        => Task.FromResult(Unprotect(ciphertext, associatedData: ReadOnlySpan<byte>.Empty));

    public Task<string> EncryptAsync(
        string plaintext,
        PayloadProtectionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(Protect(plaintext, BuildAssociatedData(context)));
    }

    public Task<string> DecryptAsync(
        string ciphertext,
        PayloadProtectionContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ciphertext);
        ArgumentNullException.ThrowIfNull(context);
        return Task.FromResult(Unprotect(ciphertext, BuildAssociatedData(context)));
    }

    private string Protect(string plaintext, ReadOnlySpan<byte> associatedData)
    {
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var ciphertext = new byte[plaintextBytes.Length];
        var tag = new byte[TagSize];

        using var aes = new AesGcm(_key, TagSize);
        aes.Encrypt(nonce, plaintextBytes, ciphertext, tag, associatedData);

        var combined = new byte[NonceSize + TagSize + ciphertext.Length];
        Buffer.BlockCopy(nonce, 0, combined, 0, NonceSize);
        Buffer.BlockCopy(tag, 0, combined, NonceSize, TagSize);
        Buffer.BlockCopy(ciphertext, 0, combined, NonceSize + TagSize, ciphertext.Length);

        return Convert.ToBase64String(combined);
    }

    private string Unprotect(string ciphertext, ReadOnlySpan<byte> associatedData)
    {
        var combined = Convert.FromBase64String(ciphertext);
        if (combined.Length < NonceSize + TagSize)
            throw new CryptographicException("Protected payload is truncated.");

        var nonce = combined.AsSpan(0, NonceSize);
        var tag = combined.AsSpan(NonceSize, TagSize);
        var cipherBytes = combined.AsSpan(NonceSize + TagSize);
        var plaintextBytes = new byte[cipherBytes.Length];

        using var aes = new AesGcm(_key, TagSize);
        aes.Decrypt(nonce, cipherBytes, tag, plaintextBytes, associatedData);

        return Encoding.UTF8.GetString(plaintextBytes);
    }

    private static byte[] BuildAssociatedData(PayloadProtectionContext context)
        => Encoding.UTF8.GetBytes($"{context.Axis}|{context.MessageId:N}|{context.ContractName}|{context.ContractVersion}|{context.TenantId ?? string.Empty}");
}
```

Register one encryptor instance per axis with separate key material for orders becoming payments and payments becoming fulfillments:

```csharp
inbox.UsePayloadEncryption(new AesGcmPayloadEncryptor(inboxKey));
outbox.UsePayloadEncryption(new AesGcmPayloadEncryptor(outboxKey));
```

## Contextual Encryption

Implement `IContextualPayloadEncryptor` when ciphertext must not move between rows. The envelope factories build a `PayloadProtectionContext` for every write, and the protectors forward the contextual overloads when the registered encryptor implements the contextual interface. Existing `IPayloadEncryptor` implementations keep working because `PayloadProtection` calls the plain methods when no contextual overload exists.

| Field | Value |
| --- | --- |
| `MessageId` | Durable message identifier |
| `ContractName`, `ContractVersion` | Stable contract stored beside the payload |
| `TenantId` | Tenant beside the payload, or `null` when unscoped |
| `Axis` | `inbox` or `outbox` |

Use the context as authenticated associated data so decryption fails when a ciphertext moves to another message, contract, tenant, or axis. The tenant identifier normalizes `null`, empty, and whitespace values to `null`, so use the normalized value when you build associated data.

## Key Rotation and Recovery

Key rotation stays an application responsibility because LiteBus stores ciphertext as opaque text under your encryptor. A common rotation keeps the previous key for reads while new writes use the next key, then re-encrypts stored rows during a maintenance window with your encryptor swapped to the new key. Back up keys before rotation, test the restore procedure on a copy of a store, and treat key loss as data loss for every payload under that key. Keep inbox and outbox keys in separate secret entries so you can rotate or restore one axis without touching the other.

## Tenant Isolation on Envelopes and Leases

Envelopes carry the tenant on `TenantScope`, with `Unscoped` for single-tenant applications and `Isolated` with an identifier for multi-tenant ones. Set the scope when the message is written:

```csharp
await inbox.AcceptAsync(
    InboxAcceptItem.WithTenant(command, "tenant-a"),
    cancellationToken).ConfigureAwait(false);

var metadata = OutboxEnqueueMetadata.Immediate with { Tenant = new TenantScope.Isolated("tenant-a") };
await outbox.EnqueueAsync(
    OutboxEnqueueItem<OrderPlacedEvent>.From(orderPlaced, metadata),
    cancellationToken).ConfigureAwait(false);
```

Set `TenantId` on processor options to limit leasing to one tenant partition, because the processor carries the value on every lease request and the lease query filters by `tenant_id`:

```csharp
inbox.UseProcessorOptions(new InboxProcessorOptions { TenantId = "tenant-a" });
```

A `null` `TenantId` (the default) leases messages for all tenants. Multi-tenant hosts typically run one processor per tenant, each with its own `TenantId`, so tenants drain at their own pace and a poison payment in one tenant never blocks fulfillment orders in another. Stores normalize a missing tenant to the empty string for idempotency scopes and persisted rows, so operator queries treat `null`, whitespace, and empty tenant as the same unscoped value. Isolation holds only when every envelope carries the right tenant and every processor filters on it.

## Outbox Per-Tenant Lease Fairness

One processor that leases for all tenants can be filled by one busy tenant. `OutboxProcessorOptions.MaxLeasedPerTenant` caps how many envelopes of one tenant a single lease call returns, so every batch leaves room for the tenants behind the busy one:

```csharp
outbox.UseProcessorOptions(new OutboxProcessorOptions { MaxLeasedPerTenant = 25 });
```

The default is `null`, which leases without a cap, and unscoped envelopes count as one tenant. The processor carries the value to the store as `OutboxLeaseRequest.MaxPerTenant`, and envelopes past the cap stay pending for a later lease call in the store order, so a cap delays a busy tenant rather than dropping its work. Use the cap with one shared processor, or run separate per-tenant processors when tenants need fully separate pacing.

## Tenant Identifier Validation and Header Trust

Lease isolation assumes every envelope carries the right tenant, so derive the tenant from the authenticated principal or a server-side mapping at the API edge. Do not accept a tenant identifier from an unsigned request header, query value, or message field and store it as the envelope tenant, because any caller who can set that value can write orders into another tenant. When your edge does read a header, authenticate the request first, map the caller to its tenant on the server, and reject requests whose claimed tenant differs from the mapped tenant.

Register the tenant shape once when identifiers follow a stricter form such as workspace GUIDs:

```csharp
registry.AddMessaging(messaging => messaging
    .UseTenancy(tenancy => tenancy
        .ValidateTenant(tenantId => Guid.TryParse(tenantId, out _))));
```

The tenancy guard, the `Tenant()` authorization policy, and tenant sources all consult the one registered validator. A mediation running in a malformed tenant is denied with `tenancy.invalid`, distinct from `tenancy.required` when no tenant is present, and an HTTP boundary answers it as an invalid request. With no validator configured, a tenant is accepted when it is not blank. The `litebus.tenancy.metadata` probe reports degraded while the default metadata provider answers, so register an application `ITenantMetadataProvider` over your tenant records when schedules need per-tenant zones and cultures.

## Tenant Routing at Dispatch

Tenant lease isolation is separate from publish routing. `ITenantRoutingStrategy.ResolveRoute(tenantId, contractName, topic)` computes the transport route for one envelope at dispatch time, and you set the strategy through `TransportOutboxDispatcherOptions.TenantRoutingStrategy` when tenants publish to different destinations:

```csharp
public sealed class TenantQueueRoutingStrategy : ITenantRoutingStrategy
{
    public string ResolveRoute(string? tenantId, string contractName, string? topic)
        => string.IsNullOrWhiteSpace(tenantId)
            ? contractName
            : $"{contractName}.{tenantId}";
}
```

An empty route result fails the dispatch, so return a non-empty destination for every tenant. Keep tenant routing at dispatch separate from lease scoping, because a per-tenant processor still needs the routing strategy to publish each tenant to its own queue or topic.

## Secret and Personal Data Hygiene

| Practice | Reason |
| --- | --- |
| Load keys from your secret store at startup | Keys in source or config files leak with the repository |
| Never log decrypted payloads or key material | Logs outlive the message and reach wider audiences |
| Log message and correlation identifiers instead | Correlates a failure without exposing order or payment data |
| Redact payload fields in handler logs | Handler exceptions often carry request data in messages |
| Back up keys apart from the store backup | A restored store without its keys cannot decrypt payloads |

## Guarantees and Limits

| Guaranteed | Not guaranteed |
| --- | --- |
| Encrypted payloads stored as opaque text at rest | Key rotation or recovery without application key management |
| Tenant filter applied in the lease query when `TenantId` is set | Isolation when an envelope or lease request carries the wrong tenant |
| At most `MaxLeasedPerTenant` envelopes per tenant per lease when set | Per-tenant pacing when the cap is unset and one tenant fills every batch |
| Contract names stay plaintext for routing and diagnostics | Payload confidentiality before `UsePayloadEncryption` is registered |
| Malformed tenant denied with `tenancy.invalid` when a validator is registered | Tenant format checking without a registered validator |

## Next

- [Tenancy](../policies/tenancy.md) -- apply mediation tenant guards and metadata providers.
- [Management Endpoints and Message States](management-endpoints.md) -- query rows by tenant through the filter fields.
- [Diagnostics, Health Checks, and Telemetry](diagnostics-and-health.md) -- read the tenancy metadata probe result.
