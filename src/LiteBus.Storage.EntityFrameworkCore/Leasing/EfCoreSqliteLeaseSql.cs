namespace LiteBus.Storage.EntityFrameworkCore.Leasing;

/// <summary>
///     Builds SQLite lease SQL statements for inbox and outbox tables using single-statement <c>UPDATE ... RETURNING</c>.
/// </summary>
internal static class EfCoreSqliteLeaseSql
{
    /// <summary>
    ///     Builds SQLite pending-lease SQL for one store table.
    /// </summary>
    /// <param name="component">The lease component.</param>
    /// <param name="qualifiedTableName">The double-quoted SQLite table name.</param>
    /// <param name="filterTenant">
    ///     <see langword="true" /> to restrict candidates to the tenant parameter at index <c>8</c>; otherwise no tenant
    ///     predicate is emitted.
    /// </param>
    /// <param name="filterMaxPerTenant">
    ///     <see langword="true" /> to bound candidate selection per tenant using a window function with the limit
    ///     parameter immediately after the optional tenant parameter; otherwise, <see langword="false" />.
    /// </param>
    /// <returns>The SQLite lease update statement with <c>RETURNING</c> projection.</returns>
    /// <remarks>
    ///     Expected raw SQL parameter slots: <c>{0}</c> pending status, <c>{1}</c> failed status, <c>{2}</c> current UTC
    ///     timestamp, <c>{3}</c> processing/publishing status, <c>{4}</c> batch size, <c>{5}</c> lease owner,
    ///     <c>{6}</c> lease expiration timestamp, <c>{7}</c> stale-in-flight cutoff, optional <c>{8}</c> tenant
    ///     identifier when <paramref name="filterTenant" /> is <see langword="true" />, and optional <c>{8}</c> or
    ///     <c>{9}</c> max-per-tenant cap when <paramref name="filterMaxPerTenant" /> is <see langword="true" />.
    /// </remarks>
    internal static string BuildLeasePending(
        EfCoreLeaseComponent component,
        string qualifiedTableName,
        bool filterTenant,
        bool filterMaxPerTenant = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(qualifiedTableName);

        var idColumn = EfCoreLeaseTableMetadata.GetIdColumn(component);
        var returningProjection = BuildReturningProjection(component);
        var tenantPredicate = filterTenant ? "\"tenant_id\" = {8} AND " : string.Empty;

        string candidateSubquery;

        if (filterMaxPerTenant)
        {
            var maxPerTenantIndex = filterTenant ? 9 : 8;

            candidateSubquery = """
                                SELECT "__ID_COLUMN__"
                                FROM (
                                    SELECT
                                        "__ID_COLUMN__",
                                        "created_at",
                                        ROW_NUMBER() OVER (
                                            PARTITION BY COALESCE("tenant_id", '')
                                            ORDER BY "created_at" ASC, "__ID_COLUMN__" ASC
                                        ) AS "tenant_rank"
                                    FROM __TABLE__
                                    WHERE
                                        __TENANT_PREDICATE__(("status" IN ({0}, {1}) AND ("visible_after" IS NULL OR "visible_after" <= {2}))
                                         OR ("status" = {3} AND "lease_expires_at" IS NOT NULL AND "lease_expires_at" <= {2})
                                         OR ("status" = {3} AND "lease_expires_at" IS NULL AND "created_at" < {7}))
                                )
                                WHERE "tenant_rank" <= {__MAX_PER_TENANT_INDEX__}
                                ORDER BY "created_at" ASC, "__ID_COLUMN__" ASC
                                LIMIT {4}
                                """
                .Replace("__MAX_PER_TENANT_INDEX__", maxPerTenantIndex.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal);
        }
        else
        {
            candidateSubquery = """
                                SELECT "__ID_COLUMN__"
                                FROM __TABLE__
                                WHERE
                                    __TENANT_PREDICATE__(("status" IN ({0}, {1}) AND ("visible_after" IS NULL OR "visible_after" <= {2}))
                                     OR ("status" = {3} AND "lease_expires_at" IS NOT NULL AND "lease_expires_at" <= {2})
                                     OR ("status" = {3} AND "lease_expires_at" IS NULL AND "created_at" < {7}))
                                ORDER BY "created_at" ASC, "__ID_COLUMN__" ASC
                                LIMIT {4}
                                """;
        }

        return """
               UPDATE __TABLE__
               SET
                   "status" = {3},
                   "lease_owner" = {5},
                   "lease_expires_at" = {6},
                   "lease_generation" = "lease_generation" + 1,
                   "attempt_count" = "attempt_count" + 1,
                   "last_attempted_at" = {2},
                   "last_lease_owner" = {5}
               WHERE "__ID_COLUMN__" IN (
                   __CANDIDATES__
               )
               RETURNING
                   __RETURNING__;
               """
            .Replace("__CANDIDATES__", candidateSubquery, StringComparison.Ordinal)
            .Replace("__TABLE__", qualifiedTableName, StringComparison.Ordinal)
            .Replace("__ID_COLUMN__", idColumn, StringComparison.Ordinal)
            .Replace("__TENANT_PREDICATE__", tenantPredicate, StringComparison.Ordinal)
            .Replace("__RETURNING__", returningProjection, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Builds SQLite targeted by-identifier lease SQL for one store table.
    /// </summary>
    /// <param name="component">The lease component.</param>
    /// <param name="qualifiedTableName">The double-quoted SQLite table name.</param>
    /// <param name="filterTenant">
    ///     <see langword="true" /> to restrict updates to the tenant parameter at index <c>7</c>; otherwise no tenant
    ///     predicate is emitted.
    /// </param>
    /// <param name="idCount">The positive number of target identifiers in the <c>IN</c> list.</param>
    /// <returns>The SQLite targeted lease update statement with <c>RETURNING</c> projection.</returns>
    /// <remarks>
    ///     Expected raw SQL parameter slots: <c>{0}</c> pending status, <c>{1}</c> failed status, <c>{2}</c> current UTC
    ///     timestamp, <c>{3}</c> processing/publishing status, <c>{4}</c> lease owner, <c>{5}</c> lease expiration
    ///     timestamp, <c>{6}</c> stale-in-flight cutoff, optional <c>{7}</c> tenant identifier when
    ///     <paramref name="filterTenant" /> is <see langword="true" />, followed by <paramref name="idCount" /> message
    ///     identifier parameters.
    /// </remarks>
    internal static string BuildLeaseById(
        EfCoreLeaseComponent component,
        string qualifiedTableName,
        bool filterTenant,
        int idCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(qualifiedTableName);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(idCount, 0);

        var idColumn = EfCoreLeaseTableMetadata.GetIdColumn(component);
        var returningProjection = BuildReturningProjection(component);
        var tenantPredicate = filterTenant ? "\"tenant_id\" = {7} AND " : string.Empty;
        var inClauseStartIndex = filterTenant ? 8 : 7;
        var inClause = BuildInClause(idCount, inClauseStartIndex);

        return """
               UPDATE __TABLE__
               SET
                   "status" = {3},
                   "lease_owner" = {4},
                   "lease_expires_at" = {5},
                   "lease_generation" = "lease_generation" + 1,
                   "attempt_count" = "attempt_count" + 1,
                   "last_attempted_at" = {2},
                   "last_lease_owner" = {4}
               WHERE "__ID_COLUMN__" IN (__IN_CLAUSE__)
                   AND __TENANT_PREDICATE__(("status" IN ({0}, {1}))
                    OR ("status" = {3} AND "lease_expires_at" IS NOT NULL AND "lease_expires_at" <= {2})
                    OR ("status" = {3} AND "lease_expires_at" IS NULL AND "created_at" < {6}))
               RETURNING
                   __RETURNING__;
               """
            .Replace("__TABLE__", qualifiedTableName, StringComparison.Ordinal)
            .Replace("__ID_COLUMN__", idColumn, StringComparison.Ordinal)
            .Replace("__IN_CLAUSE__", inClause, StringComparison.Ordinal)
            .Replace("__TENANT_PREDICATE__", tenantPredicate, StringComparison.Ordinal)
            .Replace("__RETURNING__", returningProjection, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Builds a positional parameter placeholder list for an <c>IN</c> clause.
    /// </summary>
    /// <param name="count">The number of placeholders.</param>
    /// <param name="startingIndex">The zero-based parameter slot of the first placeholder.</param>
    /// <returns>The comma-separated placeholder list.</returns>
    private static string BuildInClause(int count, int startingIndex)
    {
        var placeholders = new string[count];

        for (var index = 0; index < count; index++)
        {
            placeholders[index] = $"{{{startingIndex + index}}}";
        }

        return string.Join(", ", placeholders);
    }

    /// <summary>
    ///     Builds the <c>RETURNING</c> column list matching the mapped EF Core entity columns for one component.
    /// </summary>
    /// <param name="component">The lease component.</param>
    /// <returns>The comma-separated column projection.</returns>
    private static string BuildReturningProjection(EfCoreLeaseComponent component)
    {
        return component == EfCoreLeaseComponent.Inbox
            ? """
              "message_id",
              "contract_name",
              "contract_version",
              "payload",
              "created_at",
              "visible_after",
              "attempt_count",
              "status",
              "idempotency_key",
              "lease_owner",
              "lease_generation",
              "lease_expires_at",
              "last_error",
              "correlation_id",
              "causation_id",
              "tenant_id",
              "trace_context",
              "completed_at",
              "last_attempted_at",
              "first_failed_at",
              "dead_lettered_at",
              "last_lease_owner",
              "error_type"
              """
            : """
              "message_id",
              "contract_name",
              "contract_version",
              "payload",
              "topic",
              "handler",
              "created_at",
              "visible_after",
              "status",
              "attempt_count",
              "lease_owner",
              "lease_generation",
              "lease_expires_at",
              "last_error",
              "correlation_id",
              "causation_id",
              "tenant_id",
              "idempotency_key",
              "trace_context",
              "published_at",
              "last_attempted_at",
              "first_failed_at",
              "dead_lettered_at",
              "last_lease_owner",
              "error_type"
              """;
    }
}
