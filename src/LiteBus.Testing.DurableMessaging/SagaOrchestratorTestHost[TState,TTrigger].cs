using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging;
using LiteBus.Saga;
using LiteBus.Saga.Abstractions;
using LiteBus.Saga.Orchestration;

namespace LiteBus.Testing;

/// <summary>
///     Runs one saga step orchestrator in memory with a controllable clock for deterministic orchestrator tests.
/// </summary>
/// <typeparam name="TState">The orchestrator state type mutated in place by each step.</typeparam>
/// <typeparam name="TTrigger">The message type that starts or resumes the orchestrated workflow.</typeparam>
/// <remarks>
///     <para>
///         The host wires an in-memory saga store, an in-memory wakeup scheduler, and a recording command mediator
///         around the real <see cref="SagaOrchestratorRunner{TState, TTrigger}" />. No broker, database, or real wait
///         is involved: <see cref="AdvanceAsync(TimeSpan, string?, CancellationToken)" /> moves the fake clock and
///         resumes every wakeup whose due time falls inside the advanced window.
///     </para>
///     <para>
///         <see cref="CrashAfterStep(string)" /> arms a one-shot crash after one step key. The next pass runs and
///         checkpoints every step up to and including that key, then stops before the following step without writing
///         the pass status or scheduling a wakeup, so a later resume proves completed steps are skipped.
///     </para>
/// </remarks>
public sealed class SagaOrchestratorTestHost<TState, TTrigger>
    where TState : class
    where TTrigger : notnull
{
    /// <summary>
    ///     The maximum number of wakeup passes one <see cref="AdvanceAsync(TimeSpan, string?, CancellationToken)" />
    ///     call runs before it stops and reports that wakeups never settle.
    /// </summary>
    private const int MaxAdvancePasses = 100;

    /// <summary>
    ///     Gets the initial UTC timestamp used when the caller does not supply a clock.
    /// </summary>
    private static readonly DateTimeOffset DefaultInitialTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    ///     Gets the controllable clock that stamps saga rows, step completions, and wakeup due times.
    /// </summary>
    private readonly ManualTimeProvider _clock;

    /// <summary>
    ///     Gets the in-memory saga store that holds the orchestration checkpoints.
    /// </summary>
    private readonly InMemorySagaStore _store;

    /// <summary>
    ///     Gets the in-memory scheduler that holds wakeups until their due time.
    /// </summary>
    private readonly TestScheduler _scheduler;

    /// <summary>
    ///     Gets the recording mediator that captures participant commands sent by steps and completion.
    /// </summary>
    private readonly RecordingMediator _mediator;

    /// <summary>
    ///     Gets the crash-tracking orchestrator wrapper that injects the one-shot crash.
    /// </summary>
    private readonly CrashOrchestrator _orchestrator;

    /// <summary>
    ///     Gets the real step runner under test.
    /// </summary>
    private readonly SagaOrchestratorRunner<TState, TTrigger> _runner;

    /// <summary>
    ///     Gets the lock that serializes crash-arm mutations.
    /// </summary>
    private readonly object _crashSync = new();

    /// <summary>
    ///     Gets the step keys armed to crash after, each consumed once.
    /// </summary>
    private readonly HashSet<string> _crashAfterSteps = new(StringComparer.Ordinal);

    /// <summary>
    ///     Gets the step key whose completion arms a crash before the next step, or <see langword="null" /> when no crash is pending.
    /// </summary>
    private string? _pendingCrashAfter;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaOrchestratorTestHost{TState, TTrigger}" /> class.
    /// </summary>
    /// <param name="orchestrator">The orchestrator that defines the workflow under test.</param>
    /// <param name="clock">The controllable clock; a new clock at a fixed initial time is used when omitted.</param>
    public SagaOrchestratorTestHost(ISagaOrchestrator<TState, TTrigger> orchestrator, ManualTimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);

        _clock = clock ?? new ManualTimeProvider(DefaultInitialTime);
        _store = new InMemorySagaStore(new SystemTextJsonMessageSerializer(), _clock);
        _scheduler = new TestScheduler(_clock);
        _mediator = new RecordingMediator();
        _orchestrator = new CrashOrchestrator(orchestrator, this);
        _runner = new SagaOrchestratorRunner<TState, TTrigger>(_orchestrator, _store, _scheduler, _mediator, _clock);
    }

    /// <summary>
    ///     Gets the controllable clock that stamps saga rows, step completions, and wakeup due times.
    /// </summary>
    public ManualTimeProvider Clock => _clock;

    /// <summary>
    ///     Gets the in-memory saga store that holds the orchestration checkpoints.
    /// </summary>
    public ISagaStore Store => _store;

    /// <summary>
    ///     Gets the in-memory scheduler that holds wakeups until their due time.
    /// </summary>
    public ISagaScheduler Scheduler => _scheduler;

    /// <summary>
    ///     Gets the recording command mediator that captures participant commands.
    /// </summary>
    public ICommandMediator Commands => _mediator;

    /// <summary>
    ///     Gets the stable saga definition identifier that owns the orchestration rows.
    /// </summary>
    public string SagaDefinitionId => _orchestrator.SagaDefinitionId;

    /// <summary>
    ///     Gets a snapshot of the commands recorded since construction, in send order.
    /// </summary>
    public IReadOnlyList<object> SentCommands => _mediator.Snapshot();

    /// <summary>
    ///     Gets a snapshot of the wakeups waiting for their due time, ordered by due time.
    /// </summary>
    public IReadOnlyList<SagaOrchestratorWakeup> PendingWakeups => _scheduler.PendingWakeups();

    /// <summary>
    ///     Starts a new orchestration for one trigger message or resumes its pass when the instance already exists.
    /// </summary>
    /// <param name="trigger">The trigger message that starts or resumes the workflow.</param>
    /// <param name="tenantId">The optional tenant identifier stored on the saga correlation.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the pass checkpoints, completes, schedules its wakeup, or simulates a crash.</returns>
    public async Task StartAsync(TTrigger trigger, string? tenantId = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trigger);

        try
        {
            await _runner.RunTriggerAsync(trigger, tenantId, cancellationToken).ConfigureAwait(false);
        }
        catch (SimulatedSagaCrashException) when (!cancellationToken.IsCancellationRequested)
        {
            // A simulated crash stops the pass without the final status write or wakeup schedule,
            // mirroring a process kill after the last checkpoint. Partial checkpoints remain.
        }
    }

    /// <summary>
    ///     Resumes the orchestration pass for one correlation key.
    /// </summary>
    /// <param name="correlationKey">The business key that identifies the saga instance to resume.</param>
    /// <param name="tenantId">The optional tenant identifier stored on the saga correlation.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the pass checkpoints, completes, schedules its wakeup, or simulates a crash.</returns>
    public async Task ResumeAsync(string correlationKey, string? tenantId = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationKey);

        try
        {
            await _runner.ResumeAsync(
                new SagaOrchestratorWakeup(SagaDefinitionId, correlationKey),
                tenantId,
                cancellationToken).ConfigureAwait(false);
        }
        catch (SimulatedSagaCrashException) when (!cancellationToken.IsCancellationRequested)
        {
            // A simulated crash stops the pass without the final status write or wakeup schedule.
        }
    }

    /// <summary>
    ///     Moves the fake clock forward and resumes every wakeup whose due time falls inside the advanced window.
    /// </summary>
    /// <param name="delay">The non-negative duration to advance the fake clock.</param>
    /// <param name="tenantId">The optional tenant identifier used when resuming due wakeups.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when every due wakeup has been resumed.</returns>
    /// <remarks>
    ///     Wakeups scheduled by a resumed pass with a due time inside the same window are also resumed, so a chain
    ///     of immediately due retries settles in one call. A chain that never settles fails after
    ///     <c>100</c> passes instead of looping without bound.
    /// </remarks>
    public async Task AdvanceAsync(TimeSpan delay, string? tenantId = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);

        _clock.Advance(delay);

        for (var pass = 0; pass < MaxAdvancePasses; pass++)
        {
            var due = _scheduler.TakeDue(_clock.GetUtcNow());

            if (due.Count == 0)
            {
                return;
            }

            foreach (var wakeup in due)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    await _runner.ResumeAsync(wakeup, tenantId, cancellationToken).ConfigureAwait(false);
                }
                catch (SimulatedSagaCrashException) when (!cancellationToken.IsCancellationRequested)
                {
                    // A simulated crash consumes its wakeup without scheduling a replacement; an explicit
                    // ResumeAsync call resumes the instance from its last checkpoint.
                }
            }
        }

        throw new InvalidOperationException(
            $"Saga orchestrator test host advanced {delay} and still has due wakeups after {MaxAdvancePasses} passes. " +
            "Increase the hold delays or resume explicitly instead of chaining immediately due wakeups.");
    }

    /// <summary>
    ///     Arms a one-shot crash after one step key for the next pass that runs it.
    /// </summary>
    /// <param name="key">The stable step key whose completion stops the next pass before the following step.</param>
    /// <remarks>
    ///     The pass checkpoints the named step, then stops without the pass status write or wakeup schedule. The arm
    ///     is consumed once, so the later resume runs to completion. Arming an unknown step key fails so a misspelled
    ///     key cannot silently never crash.
    /// </remarks>
    public void CrashAfterStep(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        if (!_orchestrator.ContainsStep(key))
        {
            throw new ArgumentException(
                $"Saga orchestrator for saga definition '{SagaDefinitionId}' has no step with key '{key}'.",
                nameof(key));
        }

        lock (_crashSync)
        {
            _crashAfterSteps.Add(key);
        }
    }

    /// <summary>
    ///     Loads the persisted orchestration for one correlation key.
    /// </summary>
    /// <param name="correlationKey">The business key that identifies the saga instance.</param>
    /// <param name="tenantId">The optional tenant identifier stored on the saga correlation.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The loaded orchestration, or <see langword="null" /> when no row exists.</returns>
    public Task<SagaInstance<SagaOrchestration<TState>>?> LoadAsync(
        string correlationKey,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationKey);

        return _store.LoadAsync<SagaOrchestration<TState>>(
            new SagaCorrelation
            {
                CorrelationId = correlationKey,
                SagaDefinitionId = SagaDefinitionId,
                TenantId = tenantId
            },
            cancellationToken);
    }

    /// <summary>
    ///     Records that one step finished so a crash armed after its key stops the pass before the next step.
    /// </summary>
    /// <param name="key">The stable step key that just finished.</param>
    private void NoteStepCompleted(string key)
    {
        lock (_crashSync)
        {
            if (_pendingCrashAfter is null && _crashAfterSteps.Contains(key))
            {
                _pendingCrashAfter = key;
            }
        }
    }

    /// <summary>
    ///     Stops the pass when the previous step armed a crash.
    /// </summary>
    /// <exception cref="SimulatedSagaCrashException">The previous step armed a one-shot crash.</exception>
    private void ThrowIfPendingCrash()
    {
        string? crashedKey;

        lock (_crashSync)
        {
            crashedKey = _pendingCrashAfter;
            _pendingCrashAfter = null;

            if (crashedKey is not null)
            {
                _crashAfterSteps.Remove(crashedKey);
            }
        }

        if (crashedKey is not null)
        {
            throw new SimulatedSagaCrashException(crashedKey);
        }
    }

    /// <summary>
    ///     Wraps one orchestrator so the host can stop the pass after an armed step without changing step wiring.
    /// </summary>
    private sealed class CrashOrchestrator : ISagaOrchestrator<TState, TTrigger>
    {
        /// <summary>
        ///     Gets the orchestrator under test that defines the workflow.
        /// </summary>
        private readonly ISagaOrchestrator<TState, TTrigger> _inner;

        /// <summary>
        ///     Gets the test host that owns the crash arms.
        /// </summary>
        private readonly SagaOrchestratorTestHost<TState, TTrigger> _host;

        /// <summary>
        ///     Initializes a new instance of the <see cref="CrashOrchestrator" /> class.
        /// </summary>
        /// <param name="inner">The orchestrator under test that defines the workflow.</param>
        /// <param name="host">The test host that owns the crash arms.</param>
        internal CrashOrchestrator(ISagaOrchestrator<TState, TTrigger> inner, SagaOrchestratorTestHost<TState, TTrigger> host)
        {
            ArgumentNullException.ThrowIfNull(inner);
            ArgumentNullException.ThrowIfNull(host);

            _inner = inner;
            _host = host;
        }

        /// <inheritdoc />
        public string SagaDefinitionId => _inner.SagaDefinitionId;

        /// <inheritdoc />
        public IReadOnlyList<SagaStep<TState>> Steps => WrapSteps();

        /// <inheritdoc />
        public string CorrelationKey(TTrigger trigger)
        {
            return _inner.CorrelationKey(trigger);
        }

        /// <inheritdoc />
        public TState CreateInitialState(TTrigger trigger)
        {
            return _inner.CreateInitialState(trigger);
        }

        /// <inheritdoc />
        public Task CompleteAsync(TState state, ICommandMediator commands, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(state);
            ArgumentNullException.ThrowIfNull(commands);

            _host.ThrowIfPendingCrash();

            return _inner.CompleteAsync(state, commands, cancellationToken);
        }

        /// <summary>
        ///     Determines whether the wrapped orchestrator defines one step key.
        /// </summary>
        /// <param name="key">The stable step key to find.</param>
        /// <returns><see langword="true" /> when the orchestrator defines the step key; otherwise, <see langword="false" />.</returns>
        internal bool ContainsStep(string key)
        {
            foreach (var step in _inner.Steps)
            {
                if (string.Equals(step.Key, key, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        ///     Wraps every step so a crash armed after one key stops the pass before the following step.
        /// </summary>
        /// <returns>The wrapped steps in the wrapped orchestrator registration order.</returns>
        private List<SagaStep<TState>> WrapSteps()
        {
            List<SagaStep<TState>> wrapped = [];

            foreach (var step in _inner.Steps)
            {
                var captured = step;
                wrapped.Add(new SagaStep<TState>(
                    captured.Key,
                    (state, commands, cancellationToken) => RunStepAsync(captured, state, commands, cancellationToken),
                    captured.After));
            }

            return wrapped;
        }

        /// <summary>
        ///     Runs one wrapped step and arms the crash when its key requested one.
        /// </summary>
        /// <param name="inner">The wrapped step definition.</param>
        /// <param name="state">The orchestrator state mutated in place by the step.</param>
        /// <param name="commands">The command mediator used to send the participant command.</param>
        /// <param name="cancellationToken">A token that cancels the operation.</param>
        /// <returns>The outcome reported by the wrapped step.</returns>
        private async Task<StepOutcome> RunStepAsync(
            SagaStep<TState> inner,
            TState state,
            ICommandMediator commands,
            CancellationToken cancellationToken)
        {
            _host.ThrowIfPendingCrash();

            var outcome = await inner.RunAsync(state, commands, cancellationToken).ConfigureAwait(false);

            if (outcome is StepOutcome.Completed)
            {
                _host.NoteStepCompleted(inner.Key);
            }

            return outcome;
        }
    }

    /// <summary>
    ///     Holds scheduled wakeups in memory until the fake clock reaches their due time.
    /// </summary>
    /// <remarks>
    ///     Scheduling the same key again supersedes the pending wakeup, and cancelling a key removes it, so a
    ///     superseded or cancelled key never delivers. A wakeup for a completed saga still delivers to the runner,
    ///     which skips it because the stored row is already completed.
    /// </remarks>
    private sealed class TestScheduler : ISagaScheduler
    {
        /// <summary>
        ///     Gets the controllable clock used to compute due times.
        /// </summary>
        private readonly TimeProvider _clock;

        /// <summary>
        ///     Gets the lock that serializes pending wakeup mutations.
        /// </summary>
        private readonly object _sync = new();

        /// <summary>
        ///     Gets the pending wakeups in schedule order.
        /// </summary>
        private readonly List<ScheduledEntry> _pending = [];

        /// <summary>
        ///     Gets the sequence number assigned to the next scheduled wakeup.
        /// </summary>
        private long _sequence;

        /// <summary>
        ///     Initializes a new instance of the <see cref="TestScheduler" /> class.
        /// </summary>
        /// <param name="clock">The controllable clock used to compute due times.</param>
        internal TestScheduler(TimeProvider clock)
        {
            ArgumentNullException.ThrowIfNull(clock);

            _clock = clock;
        }

        /// <inheritdoc />
        public Task ScheduleAfterAsync<TMessage>(
            TMessage message,
            TimeSpan delay,
            string key,
            CancellationToken cancellationToken = default)
            where TMessage : notnull
        {
            ArgumentNullException.ThrowIfNull(message);
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);

            lock (_sync)
            {
                for (var index = _pending.Count - 1; index >= 0; index--)
                {
                    if (string.Equals(_pending[index].Key, key, StringComparison.Ordinal))
                    {
                        _pending.RemoveAt(index);
                    }
                }

                _pending.Add(new ScheduledEntry(message, _clock.GetUtcNow().Add(delay), delay, key, _sequence++));
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task CancelScheduledAsync(string key, CancellationToken cancellationToken = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);

            lock (_sync)
            {
                for (var index = _pending.Count - 1; index >= 0; index--)
                {
                    if (string.Equals(_pending[index].Key, key, StringComparison.Ordinal))
                    {
                        _pending.RemoveAt(index);
                    }
                }
            }

            return Task.CompletedTask;
        }

        /// <summary>
        ///     Gets a snapshot of the pending orchestrator wakeups, ordered by due time.
        /// </summary>
        /// <returns>The pending wakeups ordered by due time.</returns>
        internal List<SagaOrchestratorWakeup> PendingWakeups()
        {
            lock (_sync)
            {
                List<ScheduledEntry> ordered = [.. _pending];
                ordered.Sort(static (left, right) =>
                {
                    var due = DateTimeOffset.Compare(left.DueAt, right.DueAt);
                    return due != 0 ? due : left.Sequence.CompareTo(right.Sequence);
                });

                List<SagaOrchestratorWakeup> wakeups = [];

                foreach (var entry in ordered)
                {
                    if (entry.Message is SagaOrchestratorWakeup wakeup)
                    {
                        wakeups.Add(wakeup);
                    }
                }

                return wakeups;
            }
        }

        /// <summary>
        ///     Removes and returns every wakeup whose due time has been reached.
        /// </summary>
        /// <param name="now">The current fake time.</param>
        /// <returns>The due wakeups ordered by due time.</returns>
        internal List<SagaOrchestratorWakeup> TakeDue(DateTimeOffset now)
        {
            lock (_sync)
            {
                List<ScheduledEntry> due = [];
                List<ScheduledEntry> remaining = [];

                foreach (var entry in _pending)
                {
                    if (entry.DueAt <= now)
                    {
                        due.Add(entry);
                    }
                    else
                    {
                        remaining.Add(entry);
                    }
                }

                due.Sort(static (left, right) =>
                {
                    var compared = DateTimeOffset.Compare(left.DueAt, right.DueAt);
                    return compared != 0 ? compared : left.Sequence.CompareTo(right.Sequence);
                });

                _pending.Clear();
                _pending.AddRange(remaining);

                List<SagaOrchestratorWakeup> wakeups = [];

                foreach (var entry in due)
                {
                    if (entry.Message is SagaOrchestratorWakeup wakeup)
                    {
                        wakeups.Add(wakeup);
                    }
                }

                return wakeups;
            }
        }

        /// <summary>
        ///     Holds one scheduled wakeup with its due time and schedule key.
        /// </summary>
        /// <param name="Message">The scheduled message.</param>
        /// <param name="DueAt">The fake time when the message becomes due.</param>
        /// <param name="Delay">The delay the message was scheduled with.</param>
        /// <param name="Key">The stable schedule key; scheduling the same key again supersedes the entry.</param>
        /// <param name="Sequence">The schedule order used between entries with the same due time.</param>
        private sealed record ScheduledEntry(object Message, DateTimeOffset DueAt, TimeSpan Delay, string Key, long Sequence);
    }

    /// <summary>
    ///     Records commands sent through <see cref="ICommandMediator" /> for test assertions.
    /// </summary>
    private sealed class RecordingMediator : ICommandMediator
    {
        /// <summary>
        ///     Gets the commands recorded since construction, in send order.
        /// </summary>
        private readonly List<object> _commands = [];

        /// <summary>
        ///     Gets the lock that serializes recording mutations and snapshot reads.
        /// </summary>
        private readonly object _sync = new();

        /// <summary>
        ///     Gets a snapshot of the recorded commands, in send order.
        /// </summary>
        /// <returns>The recorded commands.</returns>
        internal IReadOnlyList<object> Snapshot()
        {
            lock (_sync)
            {
                return [.. _commands];
            }
        }

        /// <inheritdoc />
        public Task SendAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(command);

            lock (_sync)
            {
                _commands.Add(command);
            }

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task<TCommandResult> SendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(command);

            lock (_sync)
            {
                _commands.Add(command);
            }

            return Task.FromResult(default(TCommandResult)!);
        }

        /// <inheritdoc />
        public Task<MediationResult> TrySendAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(command);

            lock (_sync)
            {
                _commands.Add(command);
            }

            return Task.FromResult(MediationResult.Succeeded());
        }

        /// <inheritdoc />
        public Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(command);

            lock (_sync)
            {
                _commands.Add(command);
            }

            return Task.FromResult(MediationResult<TCommandResult>.Succeeded(default!));
        }

        /// <inheritdoc />
        public Task<MediationDecision> EvaluateAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(command);

            return Task.FromResult(MediationDecision.Allowed);
        }
    }

    /// <summary>
    ///     Marks a simulated process crash between two steps so the pass stops without its final write.
    /// </summary>
    private sealed class SimulatedSagaCrashException : OperationCanceledException
    {
        /// <summary>
        ///     Initializes a new instance of the <see cref="SimulatedSagaCrashException" /> class.
        /// </summary>
        /// <param name="stepKey">The step key whose completion stopped the pass.</param>
        internal SimulatedSagaCrashException(string stepKey)
            : base($"Simulated saga crash after step '{stepKey}'.")
        {
            StepKey = stepKey;
        }

        /// <summary>
        ///     Gets the step key whose completion stopped the pass.
        /// </summary>
        public string StepKey { get; }
    }
}
