using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Runtime.Abstractions.Scheduling;
using Microsoft.Extensions.Logging;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Evaluates one recurring registration against the clock and executes its pass without delays or timers.
/// </summary>
/// <remarks>
///     This is the deterministic counterpart to <see cref="RecurringCommandLoop" />. It preserves the loop's startup,
///     schedule, lease, missed-occurrence, and occurrence-recording rules, but leaves pacing to calls to
///     <see cref="IRecurringCommandRunner.RunDueOnceAsync" />.
/// </remarks>
internal sealed class RecurringCommandDueRun
{
    /// <summary>
    ///     The lifecycle and timing settings for this recurring registration.
    /// </summary>
    private readonly RecurringCommandHostOptions _options;

    /// <summary>
    ///     The shared schedule, or null when the registration runs by interval or per-tenant occurrences.
    /// </summary>
    private readonly ISchedule? _schedule;

    /// <summary>
    ///     Computes per-tenant occurrences and populates the sweep's pending occurrences, when configured.
    /// </summary>
    private readonly Func<DateTimeOffset, CancellationToken, ValueTask<DateTimeOffset?>>? _occurrenceProvider;

    /// <summary>
    ///     Indicates whether the tenant sweep acquires leases around each tenant instead of the whole pass.
    /// </summary>
    private readonly bool _perTenantLeasing;

    /// <summary>
    ///     Supplies the construction instant from which the first occurrence is computed.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Records lease skips, missed occurrences, and store fallback.
    /// </summary>
    private readonly ILogger _logger;

    /// <summary>
    ///     The name used by log messages for this recurring registration.
    /// </summary>
    private readonly string _displayName;

    /// <summary>
    ///     Identifies this registration in lease and occurrence records.
    /// </summary>
    private readonly string _loopName;

    /// <summary>
    ///     The instant at which deterministic pacing began.
    /// </summary>
    private readonly DateTimeOffset _startedAt;

    /// <summary>
    ///     Builds stable keys for recorded scheduled occurrences.
    /// </summary>
    private readonly IRecurringOccurrenceKey _occurrenceKey;

    /// <summary>
    ///     The process-local store used only when no occurrence store is registered.
    /// </summary>
    private readonly InMemoryRecurringOccurrenceStore _fallbackStore = new();

    /// <summary>
    ///     The next-run schedule state shared with the hosted loop of this registration.
    /// </summary>
    private readonly RecurringCommandScheduleState _scheduleState;

    /// <summary>
    ///     The occurrence store resolved from the run scope, or the process-local fallback.
    /// </summary>
    private IRecurringOccurrenceStore? _occurrenceStore;

    /// <summary>
    ///     Indicates whether the missing-store fallback has already been logged.
    /// </summary>
    private bool _fallbackLogged;

    /// <summary>
    ///     Initializes a new instance of the <see cref="RecurringCommandDueRun" /> class.
    /// </summary>
    /// <param name="options">The lifecycle and timing settings for this recurring registration.</param>
    /// <param name="timeProvider">Supplies the instant from which deterministic pacing begins.</param>
    /// <param name="logger">Records lease skips, missed occurrences, and store fallback.</param>
    /// <param name="displayName">The name used by log messages.</param>
    /// <param name="loopName">Identifies this registration in lease and occurrence records.</param>
    /// <param name="occurrenceProvider">Computes per-tenant occurrences, or null to use the shared schedule or interval.</param>
    /// <param name="perTenantLeasing">Whether the pass acquires its own lease per tenant.</param>
    /// <param name="scheduleState">
    ///     The next-run schedule state shared with the hosted loop, or <see langword="null" /> for a state owned by
    ///     this deterministic run alone.
    /// </param>
    public RecurringCommandDueRun(
        RecurringCommandHostOptions options,
        TimeProvider timeProvider,
        ILogger logger,
        string displayName,
        string loopName,
        Func<DateTimeOffset, CancellationToken, ValueTask<DateTimeOffset?>>? occurrenceProvider = null,
        bool perTenantLeasing = false,
        RecurringCommandScheduleState? scheduleState = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        ArgumentException.ThrowIfNullOrWhiteSpace(loopName);

        _options = options;
        _schedule = options.Schedule;
        _occurrenceProvider = occurrenceProvider;
        _perTenantLeasing = perTenantLeasing;
        _timeProvider = timeProvider;
        _logger = logger;
        _displayName = displayName;
        _loopName = loopName;
        _startedAt = timeProvider.GetUtcNow();
        _occurrenceKey = options.OccurrenceKey ?? DefaultRecurringOccurrenceKey.Instance;
        _scheduleState = scheduleState ?? new RecurringCommandScheduleState();
    }

    /// <summary>
    ///     Gets the next-run schedule state shared with the hosted loop of this registration.
    /// </summary>
    /// <value>The state both execution paths evaluate and advance under the shared gate.</value>
    internal RecurringCommandScheduleState ScheduleState => _scheduleState;

    /// <summary>
    ///     Runs the supplied pass once when this registration is due at <paramref name="now" />.
    /// </summary>
    /// <param name="serviceProvider">The run scope that supplies leases and occurrence storage.</param>
    /// <param name="now">The instant against which the next occurrence is evaluated.</param>
    /// <param name="passAsync">The pass to invoke at most once, reporting whether it did as much work as it was allowed to.</param>
    /// <param name="cancellationToken">A token that stops the run and any send in progress.</param>
    /// <returns>
    ///     <see langword="true" /> when the pass ran and reported more work, so this registration stays due and the
    ///     next call continues draining the same occurrence. <see langword="false" /> when the pass did not run, ran
    ///     to completion, or was skipped, in which case the schedule advanced as before.
    /// </returns>
    /// <remarks>
    ///     The pass runs under the shared schedule gate, so a pass of the hosted loop cannot interleave with this
    ///     run: whichever path runs an occurrence advances the shared next due instant before releasing the gate,
    ///     and the other path observes the advanced instant on its next evaluation. A pass that reports more work
    ///     leaves the shared instant due: the occurrence is neither recorded nor advanced past, so the next call
    ///     drains the backlog instead of waiting for a fresh occurrence. A pass that loses its lease, or that
    ///     backs off through <see cref="RecurringPassBackoffException" /> after logging why it ended, ends as a
    ///     skipped pass: the occurrence stays due, and the remaining registrations still run.
    /// </remarks>
    public async Task<bool> RunAsync(
        IServiceProvider serviceProvider,
        DateTimeOffset now,
        Func<CancellationToken, Task<bool>> passAsync,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(serviceProvider);
        ArgumentNullException.ThrowIfNull(passAsync);

        if (!_options.Enabled)
        {
            return false;
        }

        await _scheduleState.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            return await RunGatedAsync(serviceProvider, now, passAsync, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _scheduleState.Gate.Release();
        }
    }

    /// <summary>
    ///     Evaluates the shared schedule and runs the pass while the schedule gate is held.
    /// </summary>
    /// <param name="serviceProvider">The run scope that supplies leases and occurrence storage.</param>
    /// <param name="now">The instant against which the next occurrence is evaluated.</param>
    /// <param name="passAsync">The pass to invoke at most once, reporting whether it did as much work as it was allowed to.</param>
    /// <param name="cancellationToken">A token that stops the run and any send in progress.</param>
    /// <returns>
    ///     <see langword="true" /> when the pass ran and reported more work; otherwise <see langword="false" />.
    /// </returns>
    private async Task<bool> RunGatedAsync(
        IServiceProvider serviceProvider,
        DateTimeOffset now,
        Func<CancellationToken, Task<bool>> passAsync,
        CancellationToken cancellationToken)
    {
        if (!_scheduleState.Initialized)
        {
            await InitializeAsync(serviceProvider, cancellationToken).ConfigureAwait(false);
        }

        if (_scheduleState.NextRunAt is null || _scheduleState.NextRunAt.Value > now)
        {
            return false;
        }

        var scheduledOccurrence = _occurrenceProvider is null ? _scheduleState.NextRunAt : null;
        var leaseName = _options.LeaseName ?? _loopName;
        IRecurringCommandLeaseHandle? lease = null;
        var passCompleted = false;
        var leaseLostPass = false;
        var hasMoreWork = false;

        try
        {
            if (_options.RequireLease && !_perTenantLeasing)
            {
                var leaseService = (IRecurringCommandLease?) serviceProvider.GetService(typeof(IRecurringCommandLease))
                    ?? throw new LiteBusDependencyResolutionException(typeof(IRecurringCommandLease));
                lease = await leaseService.TryAcquireAsync(leaseName, cancellationToken).ConfigureAwait(false);

                if (lease is null)
                {
                    RecurringCommandLogMessages.LeaseSkipped(_logger, _displayName, leaseName);
                }
                else if (lease.LeaseLost.IsCancellationRequested)
                {
                    RecurringCommandLogMessages.LeaseLost(_logger, _displayName, leaseName);
                }
            }

            var leaseLost = lease is not null && lease.LeaseLost.IsCancellationRequested;
            var shouldRun = !_options.RequireLease || _perTenantLeasing || (lease is not null && !leaseLost);

            if (shouldRun)
            {
                if (lease is null)
                {
                    try
                    {
                        hasMoreWork = await passAsync(cancellationToken).ConfigureAwait(false);
                        passCompleted = true;
                    }
                    catch (RecurringPassBackoffException)
                    {
                        // The pass already logged why it ended, such as a per-tenant lease lost mid-send or
                        // failed tenants, and asks for a backoff without being a fault. This registration ends
                        // as a skipped pass instead of aborting the remaining registrations of the whole
                        // deterministic run, and its occurrence stays due for the next call.
                        leaseLostPass = true;
                    }
                }
                else
                {
                    using var linkedLoss = CancellationTokenSource.CreateLinkedTokenSource(
                        cancellationToken,
                        lease.LeaseLost);

                    try
                    {
                        hasMoreWork = await passAsync(linkedLoss.Token).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested
                        && lease is not null
                        && lease.LeaseLost.IsCancellationRequested)
                    {
                        // The pass observed lease loss through the linked token: end this run as a skipped
                        // pass instead of aborting the remaining registrations of the whole deterministic run.
                        RecurringCommandLogMessages.LeaseLost(_logger, _displayName, leaseName);
                        leaseLostPass = true;
                    }
                    catch (RecurringPassBackoffException)
                    {
                        // The pass already logged why it ended, such as a per-tenant lease lost mid-send or
                        // failed tenants, and asks for a backoff without being a fault. This registration ends
                        // as a skipped pass instead of aborting the remaining registrations of the whole
                        // deterministic run, and its occurrence stays due for the next call.
                        leaseLostPass = true;
                    }

                    if (!leaseLostPass && lease.LeaseLost.IsCancellationRequested)
                    {
                        // The pass completed after losing its lease, so another holder may run the same
                        // occurrence: this run neither records nor advances it.
                        RecurringCommandLogMessages.LeaseLost(_logger, _displayName, leaseName);
                        leaseLostPass = true;
                        hasMoreWork = false;
                    }

                    if (!leaseLostPass)
                    {
                        passCompleted = true;
                    }
                }
            }
            else if (leaseLost)
            {
                // The lease was already lost at acquisition: leave the occurrence due, matching the loop retry.
                leaseLostPass = true;
            }
        }
        finally
        {
            if (lease is not null)
            {
#pragma warning disable CA1031 // Do not catch general exception types
                try
                {
                    await lease.DisposeAsync().ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    // Releasing the lease must not mask the outcome the pass already produced: the failure
                    // is logged and a completed pass still records and advances below.
                    RecurringCommandLogMessages.PassFailed(_logger, _displayName, exception);
                }
#pragma warning restore CA1031
            }
        }

        if (leaseLostPass)
        {
            // Lease loss ends this registration without recording or advancing: the occurrence stays due
            // for the next call, and the remaining registrations still run.
            return false;
        }

        if (hasMoreWork)
        {
            // The pass did as much as it was allowed to and the rest of the backlog belongs to this same
            // occurrence: neither record it nor advance the schedule, so the next call runs the pass again at once.
            return true;
        }

        await AdvanceAsync(serviceProvider, now, scheduledOccurrence, passCompleted, cancellationToken)
            .ConfigureAwait(false);

        return false;
    }

    /// <summary>
    ///     Computes the first due instant from the construction time and any recorded occurrence history.
    /// </summary>
    /// <param name="serviceProvider">The run scope that supplies occurrence storage.</param>
    /// <param name="cancellationToken">A token that stops the evaluation.</param>
    /// <returns>A task that completes when the first due instant is known.</returns>
    private async Task InitializeAsync(IServiceProvider serviceProvider, CancellationToken cancellationToken)
    {
        _options.Validate();

        if (_occurrenceProvider is not null)
        {
            _scheduleState.NextRunAt = await _occurrenceProvider(_startedAt, cancellationToken).ConfigureAwait(false);
        }
        else if (_schedule is not null)
        {
            var occurrenceStore = ResolveOccurrenceStore(serviceProvider);
            var last = await occurrenceStore.GetLastAsync(_loopName, null, cancellationToken).ConfigureAwait(false);
            var plan = await RecurringOccurrencePlanner.PlanAsync(
                    (after, _) => new ValueTask<DateTimeOffset?>(_schedule.GetNextOccurrence(after)),
                    last?.ScheduledAt,
                    _startedAt,
                    _options.MissedOccurrencePolicy,
                    cancellationToken)
                .ConfigureAwait(false);

            LogMissedPlan(plan);
            _scheduleState.NextRunAt = plan.CatchUp ?? plan.Next;
        }
        else
        {
            _scheduleState.NextRunAt = _startedAt + _options.StartupDelay;
        }

        _scheduleState.Initialized = true;
    }

    /// <summary>
    ///     Records a completed scheduled occurrence and computes the next due instant without waiting.
    /// </summary>
    /// <param name="serviceProvider">The run scope that supplies occurrence storage.</param>
    /// <param name="now">The current instant used to evaluate missed occurrences.</param>
    /// <param name="scheduledOccurrence">The shared scheduled occurrence that just became due, if any.</param>
    /// <param name="passCompleted">Whether the pass completed and its occurrence should be recorded.</param>
    /// <param name="cancellationToken">A token that stops occurrence storage and schedule evaluation.</param>
    /// <returns>A task that completes when the next due instant is known.</returns>
    private async Task AdvanceAsync(
        IServiceProvider serviceProvider,
        DateTimeOffset now,
        DateTimeOffset? scheduledOccurrence,
        bool passCompleted,
        CancellationToken cancellationToken)
    {
        if (_occurrenceProvider is not null)
        {
            _scheduleState.NextRunAt = await _occurrenceProvider(now, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (_schedule is null)
        {
            _scheduleState.NextRunAt = now + _options.Interval;
            return;
        }

        if (passCompleted && scheduledOccurrence is not null)
        {
            var occurrenceStore = ResolveOccurrenceStore(serviceProvider);
            await occurrenceStore.TryRecordAsync(
                    new RecurringOccurrence(
                        _loopName,
                        null,
                        _occurrenceKey.CreateKey(_loopName, null, scheduledOccurrence.Value),
                        scheduledOccurrence.Value,
                        _timeProvider.GetUtcNow()),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var plan = await RecurringOccurrencePlanner.PlanAsync(
                (after, _) => new ValueTask<DateTimeOffset?>(_schedule.GetNextOccurrence(after)),
                scheduledOccurrence,
                now,
                _options.MissedOccurrencePolicy,
                cancellationToken)
            .ConfigureAwait(false);

        LogMissedPlan(plan);

        if (plan.CatchUp is not null)
        {
            RecurringCommandLogMessages.CatchUpPassFired(_logger, _displayName, plan.CatchUp.Value);
        }

        _scheduleState.NextRunAt = plan.CatchUp ?? plan.Next;
    }

    /// <summary>
    ///     Resolves the occurrence store from the run scope, or returns the process-local fallback.
    /// </summary>
    /// <param name="serviceProvider">The run scope that supplies occurrence storage.</param>
    /// <returns>The occurrence store for this deterministic registration.</returns>
    private IRecurringOccurrenceStore ResolveOccurrenceStore(IServiceProvider serviceProvider)
    {
        if (_occurrenceStore is not null)
        {
            return _occurrenceStore;
        }

        _occurrenceStore = (IRecurringOccurrenceStore?) serviceProvider.GetService(typeof(IRecurringOccurrenceStore));

        if (_occurrenceStore is not null)
        {
            return _occurrenceStore;
        }

        if (!_fallbackLogged)
        {
            _fallbackLogged = true;
            RecurringCommandLogMessages.OccurrenceStoreFallback(_logger, _displayName);
        }

        _occurrenceStore = _fallbackStore;
        return _occurrenceStore;
    }

    /// <summary>
    ///     Logs the missed occurrences one schedule evaluation counted.
    /// </summary>
    /// <param name="plan">The evaluated occurrence plan.</param>
    private void LogMissedPlan(RecurringOccurrencePlan plan)
    {
        if (plan.MissedCount <= 0)
        {
            return;
        }

        if (plan.Truncated)
        {
            RecurringCommandLogMessages.TruncatedMissedOccurrences(_logger, _displayName, plan.MissedCount);
        }
        else
        {
            RecurringCommandLogMessages.MissedOccurrences(_logger, _displayName, plan.MissedCount);
        }
    }
}
