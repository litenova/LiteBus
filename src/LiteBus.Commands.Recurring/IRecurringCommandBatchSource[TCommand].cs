using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands.Abstractions;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Produces commands of one type for one pass of a recurring batch loop, so a typed batch source does not have to
///     cast its commands to <see cref="ICommand" /> by hand.
/// </summary>
/// <typeparam name="TCommand">The command type the source produces.</typeparam>
/// <remarks>
///     <para>
///         A typed source implements this interface and returns <see cref="RecurringCommandBatch{TCommand}" /> from
///         <see cref="CreateBatchAsync" />. The non-generic <see cref="IRecurringCommandBatchSource" /> contract is
///         satisfied through a default interface implementation, so the source plugs into the existing recurring batch
///         loop without any manual bridging code.
///     </para>
/// </remarks>
public interface IRecurringCommandBatchSource<TCommand> : IRecurringCommandBatchSource
    where TCommand : ICommand
{
    /// <summary>
    ///     Creates the typed batch sent on one pass of the loop.
    /// </summary>
    /// <param name="cancellationToken">
    ///     A token that stops the read when the host shuts down or the lease is lost.
    /// </param>
    /// <returns>
    ///     The batch the pass sends, or <see cref="RecurringCommandBatch{TCommand}.Empty" /> when there is nothing to
    ///     send.
    /// </returns>
    new Task<RecurringCommandBatch<TCommand>> CreateBatchAsync(CancellationToken cancellationToken = default);

    /// <summary>
    ///     Adapts the typed batch to the non-generic contract the recurring loop consumes.
    /// </summary>
    /// <param name="cancellationToken">A token that stops the read when the host shuts down or the lease is lost.</param>
    /// <returns>The non-generic batch the loop sends.</returns>
    async Task<RecurringCommandBatch> IRecurringCommandBatchSource.CreateBatchAsync(CancellationToken cancellationToken)
    {
        var typed = await CreateBatchAsync(cancellationToken).ConfigureAwait(false);
        return typed;
    }
}
