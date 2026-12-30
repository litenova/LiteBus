using System.ComponentModel.DataAnnotations.Schema;
using System.Data;
using LiteBus.Storage.EntityFrameworkCore.Leasing;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Storage.EntityFrameworkCore;

/// <summary>
///     Executes provider-specific inbox and outbox lease SQL through an Entity Framework Core context.
/// </summary>
internal static class EfCoreRelationalLeaseExecutor
{
    private const int UpdateInClauseStartIndex = 7;

    internal static Task<List<TRow>> LeasePostgreSqlAsync<TRow>(
        DbContext dbContext,
        EfCoreLeaseComponent component,
        EfCoreStorageProvider provider,
        string schemaName,
        string tableName,
        int pendingStatus,
        int failedStatus,
        DateTimeOffset now,
        int processingStatus,
        int batchSize,
        string leaseOwner,
        DateTimeOffset leaseExpiresAt,
        string? tenantId,
        DateTimeOffset staleCutoff,
        CancellationToken cancellationToken)
        where TRow : class
    {
        var qualifiedTableName = EfCoreRelationalTableQualifier.Qualify(provider, schemaName, tableName);
        var sql = EfCorePostgreSqlLeaseSql.Build(component, qualifiedTableName);

        return dbContext.Database
            .SqlQueryRaw<TRow>(
                sql,
                pendingStatus,
                failedStatus,
                now,
                processingStatus,
                batchSize,
                leaseOwner,
                leaseExpiresAt,
                (object?) tenantId ?? DBNull.Value,
                staleCutoff)
            .ToListAsync(cancellationToken);
    }

    internal static Task<List<TRow>> LeaseSqlServerAsync<TRow>(
        DbContext dbContext,
        EfCoreLeaseComponent component,
        EfCoreStorageProvider provider,
        string schemaName,
        string tableName,
        int pendingStatus,
        int failedStatus,
        DateTimeOffset now,
        int processingStatus,
        int batchSize,
        string leaseOwner,
        DateTimeOffset leaseExpiresAt,
        string? tenantId,
        DateTimeOffset staleCutoff,
        CancellationToken cancellationToken)
        where TRow : class
    {
        var qualifiedTableName = EfCoreRelationalTableQualifier.Qualify(provider, schemaName, tableName);
        var sql = EfCoreSqlServerLeaseSql.Build(component, qualifiedTableName);

        return dbContext.Database
            .SqlQueryRaw<TRow>(
                sql,
                pendingStatus,
                failedStatus,
                now,
                processingStatus,
                batchSize,
                leaseOwner,
                leaseExpiresAt,
                (object?) tenantId ?? DBNull.Value,
                staleCutoff)
            .ToListAsync(cancellationToken);
    }

    internal static async Task<List<TRow>> LeaseMySqlAsync<TRow>(
        DbContext dbContext,
        EfCoreLeaseComponent component,
        EfCoreStorageProvider provider,
        string schemaName,
        string tableName,
        int pendingStatus,
        int failedStatus,
        DateTimeOffset now,
        int processingStatus,
        int batchSize,
        string leaseOwner,
        DateTimeOffset leaseExpiresAt,
        string? tenantId,
        DateTimeOffset staleCutoff,
        CancellationToken cancellationToken)
        where TRow : class
    {
        var qualifiedTableName = EfCoreRelationalTableQualifier.Qualify(provider, schemaName, tableName);
        var selectSql = EfCoreMySqlLeaseSql.BuildSelectCandidates(component, qualifiedTableName, tenantId is not null);
        var updateSqlTemplate = EfCoreMySqlLeaseSql.BuildUpdate(component, qualifiedTableName);
        var reloadSqlTemplate = EfCoreMySqlLeaseSql.BuildReload(component, qualifiedTableName);

        using var transaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            .ConfigureAwait(false);

        try
        {
            var candidateRows = await dbContext.Database
                .SqlQueryRaw<MySqlLeaseCandidateRow>(
                    selectSql,
                    pendingStatus,
                    failedStatus,
                    now,
                    processingStatus,
                    batchSize,
                    // Without a tenant the statement reads no parameter {5}; the placeholder keeps {6} in place.
                    tenantId ?? string.Empty,
                    staleCutoff)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            if (candidateRows.Count == 0)
            {
                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return [];
            }

            var candidateIds = candidateRows.ConvertAll(row => row.Value);
            var updateInClause = BuildInClause(candidateIds.Count, UpdateInClauseStartIndex);
            var updateSql = updateSqlTemplate.Replace(EfCoreMySqlLeaseSql.InClauseToken, updateInClause, StringComparison.Ordinal);

            var updateParameters = BuildLeaseParameters(
                pendingStatus,
                failedStatus,
                now,
                processingStatus,
                batchSize,
                leaseOwner,
                leaseExpiresAt,
                candidateIds);

            await dbContext.Database.ExecuteSqlRawAsync(updateSql, updateParameters, cancellationToken)
                .ConfigureAwait(false);

            var reloadInClause = BuildInClause(candidateIds.Count, 0);
            var reloadSql = reloadSqlTemplate.Replace(EfCoreMySqlLeaseSql.InClauseToken, reloadInClause, StringComparison.Ordinal);
            var reloadParameters = BuildInParameters(candidateIds);

            var rows = await dbContext.Database
                .SqlQueryRaw<TRow>(reloadSql, reloadParameters)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return rows;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
    }

    private static string BuildInClause(int count, int startingIndex)
    {
        var placeholders = new string[count];

        for (var index = 0; index < count; index++)
        {
            placeholders[index] = $"{{{startingIndex + index}}}";
        }

        return string.Join(", ", placeholders);
    }

    private static object[] BuildLeaseParameters(
        int pendingStatus,
        int failedStatus,
        DateTimeOffset now,
        int processingStatus,
        int batchSize,
        string leaseOwner,
        DateTimeOffset leaseExpiresAt,
        List<Guid> candidateIds)
    {
        var parameters = new object[UpdateInClauseStartIndex + candidateIds.Count];
        parameters[0] = pendingStatus;
        parameters[1] = failedStatus;
        parameters[2] = now;
        parameters[3] = processingStatus;
        parameters[4] = batchSize;
        parameters[5] = leaseOwner;
        parameters[6] = leaseExpiresAt;

        for (var index = 0; index < candidateIds.Count; index++)
        {
            parameters[UpdateInClauseStartIndex + index] = candidateIds[index];
        }

        return parameters;
    }

    private static object[] BuildInParameters(List<Guid> candidateIds)
    {
        var parameters = new object[candidateIds.Count];

        for (var index = 0; index < candidateIds.Count; index++)
        {
            parameters[index] = candidateIds[index];
        }

        return parameters;
    }

    private sealed class MySqlLeaseCandidateRow
    {
        [Column("Value")]
        public Guid Value { get; set; }
    }
}
