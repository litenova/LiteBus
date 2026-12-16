# Payload Encryption at Rest

**ID:** `durable-core.payload-encryption`
**Maturity:** GA

## Summary

In LiteBus, payload encryption lets inbox and outbox writers encrypt serialized payload bodies before persistence. Dispatchers decrypt after load and before deserialization. Contract names, versions, routing fields, and operator metadata remain readable.

## What It Does

Envelope factories encrypt the serialized payload before the store write, so storage adapters only ever persist ciphertext as opaque text. Dispatchers decrypt after load and before deserialization or handler mediation. Contract names, versions, routing fields, and operator metadata remain plaintext so leasing, routing, and operations keep working on stored rows.

## Public Surface

| Surface | Role |
| --- | --- |
| `IPayloadEncryptor` | Application implementation of `EncryptAsync` and `DecryptAsync` |
| `IContextualPayloadEncryptor` | Optional authenticated encryption contract that receives message and contract metadata as associated data |
| `PayloadProtectionContext` | Immutable message, contract, tenant, and axis metadata passed to contextual encryptors |
| `IInboxPayloadProtector` | Inbox-specific dependency key adapted from the configured encryptor |
| `IOutboxPayloadProtector` | Outbox-specific dependency key adapted from the configured encryptor |
| `InboxModuleBuilder.UsePayloadEncryption` | Applies protection to inbox acceptance and dispatch |
| `OutboxModuleBuilder.UsePayloadEncryption` | Applies protection to outbox enqueue and dispatch |

Register protection on each durable axis that shares the encrypted store. The encryptor below is application code. Implement `IPayloadEncryptor` against your key provider, because LiteBus provides the contract only.

```csharp
var encryptor = new ApplicationPayloadEncryptor(keyProvider);

registry.AddInbox(inbox =>
{
    inbox.UsePayloadEncryption(encryptor);
});

registry.AddOutbox(outbox =>
{
    outbox.UsePayloadEncryption(encryptor);
});
```

Inbox and outbox can use separate implementations when they use different keys or providers.

## Runtime Boundaries

| Component | Protection Operation |
| --- | --- |
| `InboxEnvelopeFactory` | Encrypts serialized commands before store insertion |
| `OutboxEnvelopeFactory` | Encrypts serialized events before store insertion |
| All transactional writers (EF Core, PostgreSQL bound and ambient, Marten queued, SQLite) | Encrypt within the caller's unit of work, through the same envelope factories |
| In-process and transport dispatchers | Decrypt stored payloads before validation or mediation |

Storage adapters treat the protected payload as opaque text. EF Core, PostgreSQL, and SQLite adapters map payload columns to text (`TEXT` on SQLite) so ciphertext does not need to be valid JSON. Contract name and version stay plaintext so the registry can select a CLR type before deserialization. Topic, correlation, tenant, visibility, and status fields also remain plaintext for leasing and operations.

Implement `IContextualPayloadEncryptor` when ciphertext must be bound to its row metadata. LiteBus passes `MessageId`, `ContractName`, `ContractVersion`, `TenantId`, and an axis value of `inbox` or `outbox`. Use these fields as authenticated associated data in an AEAD (authenticated encryption with associated data) implementation. Existing `IPayloadEncryptor` implementations remain supported but do not receive associated data.

The inbox and outbox protectors forward the contextual overloads to the configured encryptor when it implements `IContextualPayloadEncryptor`, and fall back to the plain contract otherwise. `PayloadProtectionContext.TenantId` normalizes null, empty, and whitespace values to null, so unscoped messages authenticate identically during encryption and decryption. Custom protectors can implement `IContextualPayloadEncryptor` to receive the same metadata.

## Key Rotation

LiteBus does not own keys or rotation schedules. The application encryptor can implement online rotation with a key identifier in its ciphertext format:

1. Keep historical read keys available.
2. Change the active write key.
3. Write new payloads with the new key identifier.
4. Select the matching read key from each stored ciphertext.
5. Retire a historical key only after no retained row depends on it.

For example, rows prefixed with `key-v1:` and `key-v2:` can coexist while `DecryptAsync` selects from an application key ring. New writes use `key-v2`, and old rows remain dispatchable through `key-v1`.

The test key ring in `PayloadEncryptionTests` models identifier selection and mixed historical reads. It is not a cryptographic algorithm reference. Applications should use an authenticated encryption scheme and managed key material suitable for their security requirements.

## Failure Behavior

- An encryption failure aborts accept or enqueue before the store write completes.
- A decryption failure is a dispatch failure and follows processor retry and dead-letter policy.
- Removing a historical read key while retained rows still reference it makes those rows undispatchable.
- Changing the ciphertext format requires a reader that recognizes every retained format version.

Repeated decrypt failures after a deployment usually identify missing keys, mismatched configuration, or an incompatible ciphertext format. The processor failure and dead-letter counters expose the durable impact. The encryptor should log a non-secret key identifier and failure category.

## Packages

| Package | Role |
| --- | --- |
| `LiteBus.DurableMessaging.Abstractions` | Shared `IPayloadEncryptor` contract |
| `LiteBus.Inbox.Abstractions` | Inbox protector contract |
| `LiteBus.Outbox.Abstractions` | Outbox protector contract |
| `LiteBus.Inbox` | Inbox builder surface and encryption/decryption integration |
| `LiteBus.Outbox` | Outbox builder surface and encryption/decryption integration |
| Application | Algorithm, key provider, key identifiers, rotation, and audit policy |

## Requires

- Register protection on each durable axis that shares the encrypted store, through `UsePayloadEncryption` on the inbox or outbox builder.
- Supply an application `IPayloadEncryptor` against the application key provider. LiteBus provides the contract only.

## Invariants

- Protection is optional. By default, the store holds serialized JSON as plaintext.
- Encryption runs before the payload reaches the store.
- Decryption runs before payload validation or deserialization.
- All readers of one store must retain keys for every non-expired ciphertext.
- Contract and operational metadata are not encrypted.
- Contextual encryptors must reject decryption when supplied metadata differs from the values authenticated during encryption.
- Unscoped tenant identifiers normalize to null in protection contexts.
- Transactional writers use the same axis protector as non-transactional writers.

## Non-Goals

- This capability does not provide built-in KMS, HSM, or key-vault integration.
- This capability does not provide automatic key generation, rotation, re-encryption, or retirement.
- This capability does not provide field-level payload encryption.
- This capability does not encrypt contract, routing, lease, or status columns.

## Observability

LiteBus does not emit key identifiers as metric tags because key and tenant sets can create high cardinality. Use these signals:

| Signal | Meaning |
| --- | --- |
| Writer exception | Encryption failed before durable insertion |
| `litebus.inbox.processor.failed` | An inbox decrypt, deserialize, hook, or handler failure scheduled a retry |
| `litebus.outbox.processor.failed` | An outbox decrypt, validate, or dispatch failure scheduled a retry |
| Dead-letter counters | The retry policy is exhausted, including persistent decrypt failures |
| Dispatch duration histogram | The histogram includes decrypt time inside the dispatch operation |

## Test Coverage

### Covered

- `PayloadEncryptionTests.Inbox_RoundTripsEncryptedPayloadThroughDispatch` verifies ciphertext at rest and plaintext delivery.
- `PayloadEncryptionTests.CommandInboxDispatcher_DecryptsProtectedPayload` and `EventOutboxDispatcher_DecryptsProtectedPayload` verify both in-process dispatch paths.
- `PayloadEncryptionTests.Inbox_WithRotatedKeyRing_ShouldDispatchHistoricalAndCurrentCiphertext` writes one row with `key-v1` and rotates the active key to `key-v2`. It then writes another row and dispatches both through one retained key ring.
- `InboxEnvelopeFactoryTests.CreateAsync_should_encrypt_payload_when_protector_configured` verifies the inbox writer boundary.
- `TransactionalInboxAcceptTests` and `TransactionalOutboxEnqueueTests` verify encryption inside EF Core transactional staging.
- `InboxPayloadProtectorContextTests` and `OutboxPayloadProtectorContextTests` verify contextual forwarding, cross-row rejection, and unscoped tenant round-trips.

PostgreSQL stores use the same envelope factories and opaque payload contract. Store-specific encryption does not exist.

## Related Documentation

- [Security and Tenancy](../../operations/security-and-tenancy.md)
- [Inbox](../../reliable-messaging/inbox.md)
- [Outbox](../../reliable-messaging/outbox.md)
- [Architecture](../../architecture/README.md)
