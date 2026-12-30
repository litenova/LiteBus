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
    private Func<ValueTask>? _release;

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
