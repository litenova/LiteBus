using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite.Stores;

/// <summary>
///     Resolves rows skipped by batched <c>ON CONFLICT DO NOTHING</c> inserts in SQLite using <c>json_each</c>.
/// </summary>
internal static class SqliteBatchIdempotencyLookup
{
    internal static async Task<IReadOnlyDictionary<Guid, TEnvelope>> ResolveAsync<TEnvelope>(
        Func<SqliteCommand> createCommand,
        string qualifiedTableName,
        string selectColumnsSql,
        IReadOnlyList<LookupKey> missingKeys,
        Func<SqliteDataReader, TEnvelope> readEnvelope,
        Func<TEnvelope, Guid> readMessageId,
        Func<TEnvelope, string?> readTenantId,
        Func<TEnvelope, string?> readIdempotencyKey,
        CancellationToken cancellationToken)
    {
        if (missingKeys.Count == 0)
        {
            return new Dictionary<Guid, TEnvelope>();
        }

        var messageIds = missingKeys
            .Select(key => SqliteValueEncoding.FormatGuid(key.MessageId))
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        var scopedKeys = missingKeys
            .Where(key => !string.IsNullOrWhiteSpace(key.IdempotencyKey))
            .Select(key => new ScopedIdempotencyKey(DurableTenantId.Normalize(key.TenantId), key.IdempotencyKey!))
            .Distinct()
            .ToArray();

        var messageIdsJson = JsonSerializer.Serialize(messageIds);
        var scopedKeysJson = JsonSerializer.Serialize(
            scopedKeys.Select(k => new { tenant_id = k.TenantId, idempotency_key = k.IdempotencyKey }));

        var sql = $"""
                   SELECT {selectColumnsSql}
                   FROM {qualifiedTableName}
                   WHERE message_id IN (SELECT value FROM json_each(@message_ids_json))
                      OR (
                          @has_scopes = 1
                          AND EXISTS (
                              SELECT 1
                              FROM json_each(@scoped_keys_json) AS s
                              WHERE json_extract(s.value, '$.idempotency_key') = {qualifiedTableName}.idempotency_key
                                AND json_extract(s.value, '$.tenant_id') = {qualifiedTableName}.tenant_id
                          )
                      );
                   """;

        using var command = createCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("@message_ids_json", messageIdsJson);
        command.Parameters.AddWithValue("@scoped_keys_json", scopedKeysJson);
        command.Parameters.AddWithValue("@has_scopes", scopedKeys.Length > 0 ? 1 : 0);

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
