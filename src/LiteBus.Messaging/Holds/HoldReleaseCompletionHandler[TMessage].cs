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
///     Runs at <see cref="HandlerPriorities.HoldRelease" />, strictly after <see cref="HandlerPriorities.UnitOfWork" />,
///     so a hold stays in place until the commit or rollback it guarded finished. Runs on every mediation path,
///     including denial, failure, and cancellation. A mediation whose pre-handler acquired nothing stored no lease,
///     so the handler returns without releasing anything.
/// </remarks>
[HandlerPriority(HandlerPriorities.HoldRelease)]
public sealed class HoldReleaseCompletionHandler<TMessage> : IMessageCompletionHandler<TMessage>
    where TMessage : notnull
{
    /// <summary>
    ///     Creates a completion handler that releases holds stored in the ambient execution context.
    /// </summary>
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
