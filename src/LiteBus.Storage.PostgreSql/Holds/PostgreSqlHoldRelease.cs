using System;
using System.Threading.Tasks;

namespace LiteBus.Storage.PostgreSql.Holds;

/// <summary>
///     Releases PostgreSQL transaction-bound advisory holds without contacting PostgreSQL.
/// </summary>
/// <remarks>
///     <c>pg_advisory_xact_lock</c> and <c>pg_advisory_xact_lock_shared</c> are held until the owning transaction ends,
///     so PostgreSQL releases them atomically on <c>COMMIT</c> or <c>ROLLBACK</c>. An explicit unlock would be wrong:
///     <c>pg_advisory_unlock</c> does not release transaction-scoped locks, and <c>pg_advisory_unlock_all</c> would drop
///     unrelated locks held by the same transaction. The handle exists so the pipeline disposes the hold scope only
///     after the unit of work finishes.
/// </remarks>
internal sealed class PostgreSqlHoldRelease : IAsyncDisposable
{
    /// <summary>
    ///     Releases the hold handle without contacting PostgreSQL.
    /// </summary>
    /// <returns>A completed <see cref="ValueTask" />.</returns>
    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}
