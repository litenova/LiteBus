using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Runs every registered recurring command due at one shared instant.
/// </summary>
internal sealed class RecurringCommandRunner : IRecurringCommandRunner, IDisposable
{
    /// <summary>
    ///     The recurring registrations evaluated in registration order.
    /// </summary>
    private readonly IReadOnlyList<IRecurringCommandRun> _runs;

    /// <summary>
    ///     Supplies the one instant shared by every registration in a run.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Serializes manual runs so two callers cannot fire the same occurrence concurrently.
    /// </summary>
    private readonly SemaphoreSlim _runGate = new(1, 1);

    /// <summary>
    ///     Initializes a new instance of the <see cref="RecurringCommandRunner" /> class.
    /// </summary>
    /// <param name="runs">The recurring registrations composed by the command module.</param>
    /// <param name="timeProvider">The clock that determines which registrations are due.</param>
    public RecurringCommandRunner(IEnumerable<IRecurringCommandRun> runs, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _runs = [.. runs];
        _timeProvider = timeProvider;
    }

    /// <summary>
    ///     Releases the gate that serializes manual runs.
    /// </summary>
    public void Dispose()
    {
        _runGate.Dispose();
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    public async Task RunDueOnceAsync(CancellationToken cancellationToken = default)
    {
        await _runGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            var now = _timeProvider.GetUtcNow();

            foreach (var run in _runs)
            {
                await run.RunDueOnceAsync(now, cancellationToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _runGate.Release();
        }
    }
}
