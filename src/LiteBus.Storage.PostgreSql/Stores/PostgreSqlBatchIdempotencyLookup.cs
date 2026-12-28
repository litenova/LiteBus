using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using Npgsql;

namespace LiteBus.Storage.PostgreSql.Stores;

/// <summary>
///     Resolves rows skipped by batched <c>ON CONFLICT DO NOTHING</c> inserts without per-row round trips.
/// </summary>
internal static class PostgreSqlBatchIdempotencyLookup
{
    internal static async Task<IReadOnlyDictionary<Guid, TEnvelope>> ResolveAsync<TEnvelope>(
        Func<NpgsqlCommand> createCommand,
        string tableName,
        string selectColumnsSql,
        IReadOnlyList<LookupKey> missingKeys,
        Func<NpgsqlDataReader, TEnvelope> readEnvelope,
        Func<TEnvelope, Guid> readMessageId,
        Func<TEnvelope, string?> readTenantId,
        Func<TEnvelope, string?> readIdempotencyKey,
        CancellationToken cancellationToken)
    {
        if (missingKeys.Count == 0)
        {
            return new Dictionary<Guid, TEnvelope>();
        }

        var messageIds = missingKeys.Select(key => key.MessageId).Distinct().ToArray();

        var scopedKeys = missingKeys
            .Where(key => !string.IsNullOrWhiteSpace(key.IdempotencyKey))
            .Select(key => new ScopedIdempotencyKey(DurableTenantId.Normalize(key.TenantId), key.IdempotencyKey!))
            .Distinct()
            .ToArray();

        var sql = $"""
                   SELECT {selectColumnsSql}
                   FROM {tableName}
                   WHERE message_id = ANY(@message_ids)
                      OR (cardinality(@idempotency_keys) > 0 AND (idempotency_key, tenant_id) IN (
                          SELECT scopes.idempotency_key, scopes.tenant_id
                          FROM unnest(@idempotency_keys, @tenant_ids) AS scopes(idempotency_key, tenant_id)));
                   """;

        using var command = createCommand();
        command.CommandText = sql;
        PostgreSqlParameterExtensions.AddUuidArrayParameter(command, "message_ids", messageIds);
        PostgreSqlParameterExtensions.AddTextArrayParameter(
            command,
            "idempotency_keys",
            scopedKeys.Select(key => key.IdempotencyKey).ToArray());
        PostgreSqlParameterExtensions.AddTextArrayParameter(
            command,
            "tenant_ids",
            scopedKeys.Select(key => key.TenantId).ToArray());

        Dictionary<Guid, TEnvelope> byMessageId = [];
        Dictionary<string, TEnvelope> byScope = new(StringComparer.Ordinal);

        using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);

        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var envelope = readEnvelope(reader);
            var envelopeId = readMessageId(envelope);
            byMessageId[envelopeId] = envelope;

            var idempotencyKey = readIdempotencyKey(envelope);

            if (!string.IsNullOrWhiteSpace(idempotencyKey))
            {
                byScope[DurableIdempotencyScope.CreateScopeKey(readTenantId(envelope), idempotencyKey)] = envelope;
            }
        }

        var resolved = new Dictionary<Guid, TEnvelope>(missingKeys.Count);

        foreach (var key in missingKeys)
        {
            if (byMessageId.TryGetValue(key.MessageId, out var byId))
            {
                resolved[key.MessageId] = byId;
                continue;
            }

            if (!string.IsNullOrWhiteSpace(key.IdempotencyKey) &&
                byScope.TryGetValue(
                    DurableIdempotencyScope.CreateScopeKey(key.TenantId, key.IdempotencyKey),
                    out var byKey))
            {
                resolved[key.MessageId] = byKey;
            }
        }

        return resolved;
    }

    internal readonly record struct LookupKey(Guid MessageId, string? TenantId, string? IdempotencyKey);

    private readonly record struct ScopedIdempotencyKey(string TenantId, string IdempotencyKey);
}
