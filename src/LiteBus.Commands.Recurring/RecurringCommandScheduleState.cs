using System;
using System.Threading;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     The next-run schedule state shared by the hosted loop and the deterministic runner of one recurring
///     registration.
/// </summary>
/// <remarks>
///     <para>
///         One instance belongs to one recurring background service and is handed to both its
///         <see cref="RecurringCommandLoop" /> and its <see cref="RecurringCommandDueRun" />, so the two execution
///         paths evaluate and advance one schedule instead of keeping two independent ones that could each fire
///         the same occurrence when no lease single-flights the pass.
///     </para>
///     <para>
///         <see cref="Gate" /> serializes passes: whichever path holds it runs its pass and advances
///         <see cref="NextRunAt" /> before releasing it, and the other path then observes the advanced instant and
///         waits instead of sending the same occurrence again. Callers read and write
///         <see cref="NextRunAt" /> and <see cref="Initialized" /> only while holding the gate, except for the
///         initial adoption read the loop performs under the gate as well.
///     </para>
/// </remarks>
internal sealed class RecurringCommandScheduleState : IDisposable
{
    /// <summary>
    ///     Serializes passes of the hosted loop and the deterministic runner so at most one runs at a time.
    /// </summary>
    private readonly SemaphoreSlim _gate = new(1, 1);

    /// <summary>
    ///     Indicates whether the shared gate has already been released by <see cref="Dispose" />.
    /// </summary>
    private bool _disposed;

    /// <summary>
    ///     Gets the gate that serializes passes between the hosted loop and the deterministic runner.
    /// </summary>
    /// <value>The one-count semaphore both paths acquire before evaluating or running a pass.</value>
    public SemaphoreSlim Gate => _gate;

    /// <summary>
    ///     Gets or sets the next instant at which this registration is due, shared by both execution paths.
    /// </summary>
    /// <value>
    ///     The next due instant, or <see langword="null" /> when no occurrence remains or none has been computed.
    ///     Read and written only while holding <see cref="Gate" />.
    /// </value>
    public DateTimeOffset? NextRunAt { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether the first due instant has been computed into
    ///     <see cref="NextRunAt" />.
    /// </summary>
    /// <value><see langword="true" /> once either execution path has computed the first due instant.</value>
    public bool Initialized { get; set; }

    /// <summary>
    ///     Releases the gate that serializes passes.
    /// </summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _gate.Dispose();
        _disposed = true;
        GC.SuppressFinalize(this);
    }
}
