using LiteBus.Messaging.Abstractions.DurableMessaging;

namespace LiteBus.Storage.PostgreSql.Stores;

/// <summary>
///     Shared PostgreSQL idempotency lookup SQL for durable inbox and outbox stores.
/// </summary>
internal static class PostgreSqlIdempotencyResolution
{
    internal static (string Sql, bool RequiresTenantParameter) BuildFindExistingSql(
        string tableName,
        string selectColumnsSql,
        string? idempotencyKey)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return ($"""
                    SELECT {selectColumnsSql}
                    FROM {tableName}
                    WHERE message_id = @message_id
                    LIMIT 1;
                    """, false);
        }

        return ($"""
                SELECT {selectColumnsSql}
                FROM {tableName}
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
