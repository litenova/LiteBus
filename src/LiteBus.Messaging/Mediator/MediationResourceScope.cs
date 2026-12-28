using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Messaging.Mediator;

/// <summary>
///     Disposes the dispatch scope retained for one mediation call.
/// </summary>
internal sealed class MediationResourceScope : IDisposable, IAsyncDisposable
{
    private readonly IMessageDispatchScope _dispatchScope;

    private int _disposed;

    public MediationResourceScope(
        IMessageDispatchScope dispatchScope)
    {
        ArgumentNullException.ThrowIfNull(dispatchScope);
        _dispatchScope = dispatchScope;
    }

    /// <summary>
    ///     Disposes the dispatch scope once.
    /// </summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        _dispatchScope.Dispose();
    }

    /// <summary>
    ///     Asynchronously disposes the dispatch scope once.
    /// </summary>
    /// <returns>A value task representing asynchronous dispatch-scope disposal.</returns>
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        await _dispatchScope.DisposeAsync().ConfigureAwait(false);
    }
}
