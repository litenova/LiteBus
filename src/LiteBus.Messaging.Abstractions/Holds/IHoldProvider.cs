using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Acquires ordered shared or exclusive holds for a mediation scope. Disposing the returned handle releases
///     every acquired hold.
/// </summary>
/// <example>
///     <code><![CDATA[
/// await using var hold = await holdProvider.AcquireAsync(
///     new HoldAcquireRequest(
///         [new HoldKey("order:1842:payment", HoldMode.Exclusive)],
///         TimeSpan.FromSeconds(5),
///         "order.payment.hold-conflict"));
/// ]]></code>
/// </example>
public interface IHoldProvider
{
    /// <summary>
    ///     Acquires all requested holds in the supplied canonical order within the specified patience window.
    /// </summary>
    /// <param name="request">The hold acquisition request naming the ordered keys, patience window, and conflict refusal code.</param>
    /// <param name="cancellationToken">Cancels the acquisition attempt before it completes.</param>
    /// <returns>An <see cref="IAsyncDisposable" /> handle that releases all acquired holds on disposal.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="request" /> is <see langword="null" />.</exception>
    /// <exception cref="HoldConflictException">One or more holds cannot be acquired within <see cref="HoldAcquireRequest.Patience" />.</exception>
    Task<IAsyncDisposable> AcquireAsync(
        HoldAcquireRequest request,
        CancellationToken cancellationToken = default);
}
