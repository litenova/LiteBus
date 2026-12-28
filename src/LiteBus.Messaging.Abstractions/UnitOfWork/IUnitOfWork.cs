using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Commits the work one mediation staged, such as the transaction a command handler wrote through.
/// </summary>
/// <remarks>
///     <para>
///         LiteBus calls <see cref="CommitAsync" /> once, from a completion handler at
///         <see cref="HandlerPriorities.UnitOfWork" />, when the mediation ends with
///         <see cref="MediationOutcome.Succeeded" />. That position runs after every other completion handler, so work
///         staged by completion handlers, such as an audit record, commits in the same transaction.
///     </para>
///     <para>
///         LiteBus never calls it for a denial, a validation failure, a shortcut answer, a fault, or a cancellation.
///         A shortcut answer reports <see cref="MediationResult.IsSuccess" /> as <see langword="true" />, but the main
///         handler never ran and staged nothing, so the shortcut ending does not commit. LiteBus never opens or owns
///         the transaction: the application opens it, stages work into it, and the implementation releases uncommitted
///         work, usually on <c>Dispose</c> when the mediation scope ends.
///     </para>
///     <para>
///         A commit that throws fails the mediation. After a success the exception propagates to the caller, so a
///         concurrency conflict is reported instead of losing the write.
///     </para>
/// </remarks>
/// <example>
///     <code><![CDATA[
/// public sealed class OrderUnitOfWork : IUnitOfWork
/// {
///     public async Task CommitAsync(CancellationToken cancellationToken = default)
///     {
///         await _context.SaveChangesAsync(cancellationToken);
///     }
/// }
/// ]]></code>
/// </example>
public interface IUnitOfWork
{
    /// <summary>
    ///     Commits the work the mediation staged.
    /// </summary>
    /// <param name="cancellationToken">Cancels the commit before it completes.</param>
    /// <returns>A task representing the asynchronous commit operation.</returns>
    /// <remarks>
    ///     The completion stage is not cancellable, so the token is <see cref="CancellationToken.None" />; a commit
    ///     that needs a deadline applies its own.
    /// </remarks>
    Task CommitAsync(CancellationToken cancellationToken = default);
}
