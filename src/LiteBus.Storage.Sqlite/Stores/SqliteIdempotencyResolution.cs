using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Storage.Sqlite.Stores;

/// <summary>
///     Shared SQLite idempotency lookup SQL for durable inbox and outbox stores.
/// </summary>
internal static class SqliteIdempotencyResolution
{
    internal static (string Sql, bool RequiresTenantParameter) BuildFindExistingSql(
        string qualifiedTableName,
        string selectColumnsSql,
        string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return ($"""
                    SELECT {selectColumnsSql}
                    FROM {qualifiedTableName}
                    WHERE message_id = @message_id
                    LIMIT 1;
                    """, false);
        }

        return ($"""
                SELECT {selectColumnsSql}
                FROM {qualifiedTableName}
                WHERE message_id = @message_id
                   OR (idempotency_key = @idempotency_key AND tenant_id = @tenant_id)
                ORDER BY CASE WHEN message_id = @message_id THEN 0 ELSE 1 END
                LIMIT 1;
                """, true);
    }

    internal static string NormalizeTenantParameter(string? tenantId)
    {
        return DurableTenantId.Normalize(tenantId);
    }

    internal static string CreateScopeKey(string? tenantId, string idempotencyKey)
    {
        return DurableIdempotencyScope.CreateScopeKey(tenantId, idempotencyKey);
    }
}
