using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Queries;

/// <summary>
///     Satisfies the query unit-of-work port without committing any storage work.
/// </summary>
/// <remarks>
///     Register it through <see cref="QueryModuleBuilder.UseNoOpUnitOfWork" /> when query handlers only read, or when
///     another axis owns the transaction. The query completion pipeline retains its normal shape, but its commit is a
///     deliberate no-op rather than an omitted registration.
/// </remarks>
public sealed class NoOpUnitOfWork : IUnitOfWork
{
    /// <inheritdoc />
    public Task CommitAsync(CancellationToken cancellationToken = default)
    {
        return Task.CompletedTask;
    }
}
