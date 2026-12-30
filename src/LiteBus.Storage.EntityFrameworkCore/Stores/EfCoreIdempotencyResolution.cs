using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Storage.EntityFrameworkCore.Stores;

/// <summary>
///     Shared idempotency resolution helpers for Entity Framework Core durable stores.
/// </summary>
internal static class EfCoreIdempotencyResolution
{
    internal static string NormalizeTenantId(string? tenantId)
    {
        return DurableTenantId.Normalize(tenantId);
    }

    internal static string CreateScopeKey(string? tenantId, string idempotencyKey)
    {
        return DurableIdempotencyScope.CreateScopeKey(tenantId, idempotencyKey);
    }

    internal static void RememberBatchResult<TEnvelope>(
        Dictionary<Guid, TEnvelope> seenIds,
        Dictionary<string, TEnvelope> seenIdempotencyScopes,
        TEnvelope envelope,
        TEnvelope result,
        Func<TEnvelope, Guid> readMessageId,
        Func<TEnvelope, string?> readTenantId,
        Func<TEnvelope, string?> readIdempotencyKey)
    {
        seenIds[readMessageId(envelope)] = result;

        var idempotencyKey = readIdempotencyKey(envelope);

        if (!string.IsNullOrWhiteSpace(idempotencyKey))
        {
            seenIdempotencyScopes[CreateScopeKey(readTenantId(envelope), idempotencyKey)] = result;
        }
    }

    internal static bool TryGetBatchDuplicate<TEnvelope>(
        Dictionary<string, TEnvelope> seenIdempotencyScopes,
        TEnvelope envelope,
        Func<TEnvelope, string?> readTenantId,
        Func<TEnvelope, string?> readIdempotencyKey,
        out TEnvelope duplicate)
    {
        var idempotencyKey = readIdempotencyKey(envelope);

        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            duplicate = default!;
            return false;
        }

        return seenIdempotencyScopes.TryGetValue(
            CreateScopeKey(readTenantId(envelope), idempotencyKey),
            out duplicate!);
    }
}
