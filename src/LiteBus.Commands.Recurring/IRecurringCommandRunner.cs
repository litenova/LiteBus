using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Runs one deterministic pass over every recurring command registration whose next occurrence is due.
/// </summary>
/// <remarks>
///     Resolve this service in tests and development tools to advance recurring work through the configured
///     <see cref="TimeProvider" /> without starting background timers or sleeping. Interval registrations run once
///     immediately after their startup delay, matching the background loops, and then become due again after their
///     intervals. Scheduled registrations become due at the occurrences computed from the clock.
/// </remarks>
public interface IRecurringCommandRunner
{
    /// <summary>
    ///     Sends every recurring command, batch, and tenant sweep whose occurrence is due at the current clock time.
    /// </summary>
    /// <param name="cancellationToken">A token that stops the run and any send in progress.</param>
    /// <returns>A task that completes after each due registration has run at most once.</returns>
    /// <remarks>
    ///     Registrations run sequentially in registration order. A registration that reports more work still runs only
    ///     once. An exception propagates to the caller and leaves that registration due for a later call.
    /// </remarks>
    Task RunDueOnceAsync(CancellationToken cancellationToken = default);
}
