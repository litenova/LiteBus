using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.Holds;

/// <summary>
///     Acquires pipeline holds through a keyed pool of in-process reader-writer gates.
/// </summary>
/// <remarks>
///     <para>
///         One gate guards each hold key. Shared holders overlap: a shared acquisition succeeds while no exclusive
///         holder owns the gate. An exclusive acquisition waits until every shared holder left and blocks every new
///         holder while it stays, which is what prevents reader and writer steps from interleaving across async query
///         and repository steps before a single-node store takes its write lock.
///     </para>
///     <para>
///         Waiters wake whenever a holder leaves and retry in arrival order only by chance of scheduling: continuous
///         shared load can delay an exclusive waiter until its patience expires as a conflict. A deployment needing
///         fairness or multi-replica coordination uses a store-backed provider instead.
///     </para>
///     <para>
///         Gates are created on first use and kept for the life of the provider, so a key that is never requested
///         again costs one small gate object. The provider is stateless apart from the gates and safe to register as
///         a singleton.
///     </para>
/// </remarks>
public sealed class InProcessHoldProvider : IHoldProvider
{
    /// <summary>
    ///     The reader-writer gate per hold key, created on first use and kept for the life of the provider.
    /// </summary>
    private readonly ConcurrentDictionary<string, KeyGate> _gates = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public async Task<IAsyncDisposable> AcquireAsync(
        HoldAcquireRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var orderedKeys = request.Keys;
        var patience = request.Patience;
        var conflictRefusalCode = request.ConflictRefusalCode;

        if (orderedKeys.Count == 0)
        {
            return new HoldLease(static () => ValueTask.CompletedTask);
        }

        var deadline = DateTimeOffset.UtcNow + patience;
        var acquired = new List<(KeyGate Gate, HoldMode Mode)>(orderedKeys.Count);
        var completed = false;

        try
        {
            foreach (var key in orderedKeys)
            {
                ArgumentNullException.ThrowIfNull(key);

                var gate = _gates.GetOrAdd(key.Key, static _ => new KeyGate());
                await gate.AcquireAsync(key.Mode, key.Key, deadline, orderedKeys, conflictRefusalCode, cancellationToken).ConfigureAwait(false);
                acquired.Add((gate, key.Mode));
            }

            completed = true;

            return new HoldLease(() =>
            {
                ReleaseAcquired(acquired);
                return ValueTask.CompletedTask;
            });
        }
        finally
        {
            if (!completed)
            {
                ReleaseAcquired(acquired);
            }
        }
    }

    /// <summary>
    ///     Releases acquired holds in reverse acquisition order.
    /// </summary>
    /// <param name="acquired">The holds acquired so far, in acquisition order.</param>
    private static void ReleaseAcquired(List<(KeyGate Gate, HoldMode Mode)> acquired)
    {
        for (var index = acquired.Count - 1; index >= 0; index--)
        {
            acquired[index].Gate.Release(acquired[index].Mode);
        }
    }

    /// <summary>
    ///     Guards one hold key, letting shared holders overlap while an exclusive holder stays alone.
    /// </summary>
    private sealed class KeyGate
    {
        /// <summary>
        ///     Guards the reader count, the writer flag, and the current turn signal.
        /// </summary>
        private readonly Lock _gate = new();

        /// <summary>
        ///     The shared holds currently inside the gate.
        /// </summary>
        private int _readers;

        /// <summary>
        ///     Whether an exclusive hold currently owns the gate.
        /// </summary>
        private bool _writer;

        /// <summary>
        ///     Completes whenever a holder leaves, waking waiters to retry acquisition.
        /// </summary>
        private TaskCompletionSource<bool> _turn = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>
        ///     Acquires the gate in the requested mode, waiting until the deadline before reporting a conflict.
        /// </summary>
        /// <param name="mode">The acquisition mode requested for the key.</param>
        /// <param name="key">The hold key being acquired, named in the conflict description.</param>
        /// <param name="deadline">The instant after which acquisition reports a conflict instead of waiting.</param>
        /// <param name="keys">The ordered hold keys carried by the reported conflict.</param>
        /// <param name="conflictRefusalCode">The refusal code carried by the reported conflict.</param>
        /// <param name="cancellationToken">The cancellation token for the acquisition attempt.</param>
        /// <returns>A task representing the asynchronous acquisition operation.</returns>
        /// <exception cref="HoldConflictException">The deadline passed before the gate admitted the request.</exception>
        internal async Task AcquireAsync(
            HoldMode mode,
            string key,
            DateTimeOffset deadline,
            IReadOnlyList<HoldKey> keys,
            string conflictRefusalCode,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            while (true)
            {
                Task turn;

                lock (_gate)
                {
                    if (TryEnter(mode))
                    {
                        return;
                    }

                    if (DateTimeOffset.UtcNow >= deadline)
                    {
                        throw new HoldConflictException(
                            conflictRefusalCode,
                            keys,
                            $"Timed out acquiring hold '{key}' ({conflictRefusalCode}).");
                    }

                    turn = _turn.Task;
                }

                var remaining = deadline - DateTimeOffset.UtcNow;

                if (remaining < TimeSpan.Zero)
                {
                    remaining = TimeSpan.Zero;
                }

                try
                {
                    await turn.WaitAsync(remaining, cancellationToken).ConfigureAwait(false);
                }
                catch (TimeoutException)
                {
                    // The patience window elapsed while waiting for a holder to leave. The next pass observes the
                    // expired deadline and reports the conflict instead of waiting again.
                }
            }
        }

        /// <summary>
        ///     Releases one hold and wakes waiters to retry acquisition.
        /// </summary>
        /// <param name="mode">The mode the released hold was acquired in.</param>
        internal void Release(HoldMode mode)
        {
            lock (_gate)
            {
                if (mode == HoldMode.Exclusive)
                {
                    _writer = false;
                }
                else
                {
                    _readers--;
                }

                _turn.TrySetResult(true);
                _turn = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            }
        }

        /// <summary>
        ///     Tries to enter the gate in the requested mode without waiting.
        /// </summary>
        /// <param name="mode">The acquisition mode requested for the key.</param>
        /// <returns>
        ///     <see langword="true" /> when the gate admitted the request; otherwise, <see langword="false" />.
        /// </returns>
        private bool TryEnter(HoldMode mode)
        {
            if (mode == HoldMode.Exclusive)
            {
                if (_writer || _readers > 0)
                {
                    return false;
                }

                _writer = true;
                return true;
            }

            if (_writer)
            {
                return false;
            }

            _readers++;
            return true;
        }
    }
}
