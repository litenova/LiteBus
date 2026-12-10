using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Acquires ordered shared or exclusive holds for a mediation scope and releases them on disposal.
/// </summary>
public interface IHoldProvider
{
    /// <summary>
    ///     Acquires all requested holds in the supplied canonical order within the specified patience window.
    /// </summary>
    /// <param name="request">The hold acquisition request naming the ordered keys, patience window, and conflict refusal code.</param>
    /// <param name="cancellationToken">The cancellation token for the acquisition attempt.</param>
    /// <returns>An <see cref="IAsyncDisposable" /> handle that releases all acquired holds on disposal.</returns>
    /// <exception cref="HoldConflictException">Thrown when one or more holds cannot be acquired within <see cref="HoldAcquireRequest.Patience" />.</exception>
    Task<IAsyncDisposable> AcquireAsync(
        HoldAcquireRequest request,
        CancellationToken cancellationToken = default);
}
