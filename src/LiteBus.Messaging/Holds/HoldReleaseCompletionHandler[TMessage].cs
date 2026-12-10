using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.Holds;

/// <summary>
///     Releases the pipeline holds a message acquired once its unit of work finished.
/// </summary>
/// <typeparam name="TMessage">The type of message this completion handler releases holds for.</typeparam>
/// <remarks>
///     <para>
///         Runs at <see cref="HandlerPriorities.HoldRelease" />, strictly after
///         <see cref="HandlerPriorities.UnitOfWork" />, so an exclusive hold still blocks a competing mediation
///         until the commit or rollback it guarded finished. Releasing only after the commit prevents any visibility
///         race between unlock and commit.
///     </para>
///     <para>
///         Runs on every mediation path, including denial, failure, and cancellation. A mediation whose pre-handler
///         acquired nothing stored no lease, so the handler observes nothing to release and returns.
///     </para>
/// </remarks>
[HandlerPriority(HandlerPriorities.HoldRelease)]
public sealed class HoldReleaseCompletionHandler<TMessage> : IMessageCompletionHandler<TMessage>
    where TMessage : notnull
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="HoldReleaseCompletionHandler{TMessage}" /> class.
    /// </summary>
    /// <remarks>
    ///     The lease comes from the ambient execution context the pre-handler stored it in, so the constructor
    ///     takes no services.
    /// </remarks>
    public HoldReleaseCompletionHandler()
    {
    }

    /// <inheritdoc />
    public async Task HandleCompletionAsync(MessageCompletionContext<TMessage> context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        var ambient = AmbientExecutionContext.GetCurrentOrDefault();

        if (ambient is null)
        {
            return;
        }

        if (!ambient.Data.TryGet<HoldLease>(out var lease) || lease is null)
        {
            return;
        }

        ambient.Data.Remove<HoldLease>();

        await lease.DisposeAsync().ConfigureAwait(false);
    }
}
