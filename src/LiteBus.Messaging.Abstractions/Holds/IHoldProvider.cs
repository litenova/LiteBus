using System;
using System.Collections.Generic;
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
    /// <param name="orderedKeys">The deduplicated hold keys sorted ordinally by key.</param>
    /// <param name="patience">The maximum time to wait before refusing with conflict.</param>
    /// <param name="conflictRefusalCode">The refusal code carried when acquisition times out.</param>
    /// <param name="cancellationToken">The cancellation token for the acquisition attempt.</param>
    /// <returns>An <see cref="IAsyncDisposable" /> handle that releases all acquired holds on disposal.</returns>
    /// <exception cref="HoldConflictException">Thrown when one or more holds cannot be acquired within <paramref name="patience" />.</exception>
    Task<IAsyncDisposable> AcquireAsync(
        IReadOnlyList<HoldKey> orderedKeys,
        TimeSpan patience,
        string conflictRefusalCode,
        CancellationToken cancellationToken);
}
