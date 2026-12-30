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
    private readonly SemaphoreSlim _gate = new(1, 1);

    private bool _disposed;

    public SemaphoreSlim Gate => _gate;

    public DateTimeOffset? NextRunAt { get; set; }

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
