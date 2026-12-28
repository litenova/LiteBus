using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Runs every registered recurring command due at one shared instant.
/// </summary>
/// <remarks>
///     One registration failing never starves the registrations after it: the failure is logged, the remaining due
///     registrations still run, and the failure is rethrown to the caller only after the pass completes. A single
///     failure rethrows as itself through its captured <see cref="ExceptionDispatchInfo" />; several failures throw
///     one <see cref="AggregateException" /> holding each failure in registration order. Cancellation is not
///     isolated: it stops the pass at once and propagates without running the remaining registrations.
/// </remarks>
internal sealed class RecurringCommandRunner : IRecurringCommandRunner, IDisposable
{
    private readonly IReadOnlyList<IRecurringCommandRun> _runs;

    private readonly TimeProvider _timeProvider;

    private readonly ILogger<RecurringCommandRunner> _logger;

    private readonly SemaphoreSlim _runGate = new(1, 1);

    public RecurringCommandRunner(
        IEnumerable<IRecurringCommandRun> runs,
        TimeProvider timeProvider,
        ILogger<RecurringCommandRunner>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(runs);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _runs = [.. runs];
        _timeProvider = timeProvider;
        _logger = logger ?? NullLogger<RecurringCommandRunner>.Instance;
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
            List<ExceptionDispatchInfo>? failures = null;

            foreach (var run in _runs)
            {
                try
                {
                    await run.RunDueOnceAsync(now, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Cancellation stops the whole pass: the remaining registrations do not run, and the caller
                    // observes the cancellation instead of a collected failure.
                    throw;
                }
#pragma warning disable CA1031 // Do not catch general exception types
                catch (Exception exception)
                {
                    // A registration is application code whose failure must stay isolated to itself: it is logged
                    // with the exception, the remaining due registrations still run, and the captured failure is
                    // rethrown after the pass so the caller still observes it with its original stack trace.
                    RecurringCommandLogMessages.RegistrationFailed(
                        _logger,
                        run.GetType().Name,
                        exception);
                    (failures ??= []).Add(ExceptionDispatchInfo.Capture(exception));
                }
#pragma warning restore CA1031
            }

            if (failures is { Count: 1 })
            {
                failures[0].Throw();
            }
            else if (failures is { Count: > 1 })
            {
                throw new AggregateException(
                    "Several recurring registrations failed during one deterministic run.",
                    failures.Select(static failure => failure.SourceException));
            }
        }
        finally
        {
            _runGate.Release();
        }
    }
}
