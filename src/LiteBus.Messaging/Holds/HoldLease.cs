using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Messaging.Holds;

/// <summary>
///     Holds the acquired pipeline holds for one mediation and releases them when the mediation ends.
/// </summary>
/// <remarks>
///     <para>
///         The hold pre-handler stores one lease in the ambient execution context after acquiring every declared
///         key, and the hold release completion handler disposes it after the unit of work finished. Releasing in
///         reverse acquisition order keeps multi-key release symmetric with the canonical acquisition order.
///     </para>
///     <para>
///         Disposal runs once: a second disposal observes no remaining release and completes without touching the
///         provider.
///     </para>
/// </remarks>
internal sealed class HoldLease : IAsyncDisposable
{
    /// <summary>
    ///     Releases every acquired hold in reverse acquisition order, or <see langword="null" /> once released.
    /// </summary>
    private Func<ValueTask>? _release;

    /// <summary>
    ///     Initializes a new instance of the <see cref="HoldLease" /> class.
    /// </summary>
    /// <param name="release">Releases every acquired hold in reverse acquisition order.</param>
    /// <exception cref="ArgumentNullException"><paramref name="release" /> is <see langword="null" />.</exception>
    internal HoldLease(Func<ValueTask> release)
    {
        ArgumentNullException.ThrowIfNull(release);

        _release = release;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        var release = Interlocked.Exchange(ref _release, null);

        if (release is null)
        {
            return;
        }

        await release().ConfigureAwait(false);
    }
}
