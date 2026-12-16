using System.Collections.Generic;
using System.Linq;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;
using Microsoft.Extensions.Logging;

namespace LiteBus.Saga.Orchestration;

/// <summary>
///     Runs one step orchestrator pass: it loads the persisted orchestration, runs every step that is not completed and
///     whose <see cref="SagaStep{TState}.After" /> dependencies are completed, checkpoints after every step that ran,
///     and either completes the saga or holds it with a scheduled wakeup.
/// </summary>
/// <remarks>
///     <para>
///         A step whose dependency is not <see cref="SagaStepStatus.Completed" /> is skipped in the pass: its checkpoint
///         stays as it was, no command is sent, and it adds no retry delay of its own. Steps without dependencies still
///         run in the same pass.
///     </para>
///     <para>
///         Passes for one correlation are serialized by an in-process gate that covers both trigger and wakeup passes,
///         so two deliveries for the same saga never run concurrently in one process and never both invoke the
///         completion command. A pass that loses an optimistic-concurrency race reloads the row and retries, up to a
///         bounded number of attempts. Completion stays at-least-once across processes: a retry that finds the saga
///         already completed does not invoke completion again, but a retry that finds it not yet completed may repeat
///         steps whose participant commands already ran, so participant commands must be idempotent.
///     </para>
/// </remarks>
/// <typeparam name="TState">The orchestrator state type, mutated in place by each step.</typeparam>
/// <typeparam name="TTrigger">The message type that starts or resumes the orchestrated workflow.</typeparam>
public sealed class SagaOrchestratorRunner<TState, TTrigger> : ISagaOrchestratorWakeupTarget
    where TState : class
    where TTrigger : notnull
{
    /// <summary>
    ///     The retry delay recorded when a step throws instead of reporting an outcome.
    /// </summary>
    private static readonly TimeSpan DefaultStepRetryDelay = TimeSpan.FromHours(1);

    /// <summary>
    ///     The maximum number of times one pass reloads and retries after an optimistic-concurrency conflict.
    /// </summary>
    private const int MaxPassAttempts = 3;

    /// <summary>
    ///     The synchronization object that guards <see cref="CorrelationGates" /> registration and removal.
    /// </summary>
    private static readonly object CorrelationGateSync = new();

    /// <summary>
    ///     The per-correlation gates that serialize passes for one saga instance, shared by every runner instance for
    ///     this state and trigger pair so scoped runners still exclude each other.
    /// </summary>
    private static readonly Dictionary<string, CorrelationGate> CorrelationGates = new(StringComparer.Ordinal);

    /// <summary>
    ///     Writes the step fault event when a step throws instead of reporting an outcome.
    /// </summary>
    private static readonly Action<ILogger, string, string, Exception?> StepFaultMessage =
        LoggerMessage.Define<string, string>(
            LogLevel.Warning,
            new EventId(3001, nameof(StepFault)),
            "Saga step '{StepKey}' for saga definition '{SagaDefinitionId}' threw and is recorded as failed.");

    /// <summary>
    ///     Writes the stale wakeup event when a wakeup arrives for an orchestration row that no longer exists.
    /// </summary>
    private static readonly Action<ILogger, string, string, Exception?> StaleWakeupMessage =
        LoggerMessage.Define<string, string>(
            LogLevel.Debug,
            new EventId(3002, nameof(StaleWakeup)),
            "Saga orchestrator wakeup for saga definition '{SagaDefinitionId}' and correlation '{CorrelationKey}' has no orchestration row and is skipped.");

    /// <summary>
    ///     Gets the orchestrator that defines the workflow.
    /// </summary>
    private readonly ISagaOrchestrator<TState, TTrigger> _orchestrator;

    /// <summary>
    ///     Gets the durable saga store that holds the orchestration checkpoints.
    /// </summary>
    private readonly ISagaStore _store;

    /// <summary>
    ///     Gets the scheduler used to wake held and failed passes.
    /// </summary>
    private readonly ISagaScheduler _scheduler;

    /// <summary>
    ///     Gets the command mediator used to send participant commands.
    /// </summary>
    private readonly ICommandMediator _commands;

    /// <summary>
    ///     Gets the clock used to stamp step completion times.
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    ///     Gets the optional logger used for step fault and stale wakeup diagnostics.
    /// </summary>
    private readonly ILogger<SagaOrchestratorRunner<TState, TTrigger>>? _logger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaOrchestratorRunner{TState, TTrigger}" /> class.
    /// </summary>
    /// <param name="orchestrator">The orchestrator that defines the workflow.</param>
    /// <param name="store">The durable saga store that holds the orchestration checkpoints.</param>
    /// <param name="scheduler">The scheduler used to wake held and failed passes.</param>
    /// <param name="commands">The command mediator used to send participant commands.</param>
    /// <param name="clock">The optional clock used to stamp step completion times.</param>
    /// <param name="logger">The optional logger used for step fault and stale wakeup diagnostics.</param>
    public SagaOrchestratorRunner(
        ISagaOrchestrator<TState, TTrigger> orchestrator,
        ISagaStore store,
        ISagaScheduler scheduler,
        ICommandMediator commands,
        TimeProvider? clock = null,
        ILogger<SagaOrchestratorRunner<TState, TTrigger>>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(orchestrator);
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(commands);

        _orchestrator = orchestrator;
        _store = store;
        _scheduler = scheduler;
        _commands = commands;
        _clock = clock ?? TimeProvider.System;
        _logger = logger;
    }

    /// <inheritdoc />
    string ISagaOrchestratorWakeupTarget.SagaDefinitionId => _orchestrator.SagaDefinitionId;

    /// <inheritdoc />
    Task ISagaOrchestratorWakeupTarget.ResumeAsync(
        SagaOrchestratorWakeup wakeup,
        string? tenantId,
        CancellationToken cancellationToken)
    {
        return ResumeAsync(wakeup, tenantId, cancellationToken);
    }

    /// <summary>
    ///     Starts a new orchestration for one trigger message or resumes its pass when the instance already exists.
    /// </summary>
    /// <param name="trigger">The trigger message that starts or resumes the workflow.</param>
    /// <param name="tenantId">The optional tenant identifier stored on the saga correlation.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the pass checkpoints, completes, or schedules its wakeup.</returns>
    /// <exception cref="ArgumentException">
    ///     The trigger business key is blank, so no saga instance can be identified.
    /// </exception>
    public async Task RunTriggerAsync(TTrigger trigger, string? tenantId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trigger);

        var correlationKey = _orchestrator.CorrelationKey(trigger);

        if (string.IsNullOrWhiteSpace(correlationKey))
        {
            throw new ArgumentException(
                $"Saga orchestrator for saga definition '{_orchestrator.SagaDefinitionId}' returned a blank correlation key for its trigger.",
                nameof(trigger));
        }

        await RunPassAsync(
                new SagaCorrelation
                {
                    CorrelationId = correlationKey,
                    SagaDefinitionId = _orchestrator.SagaDefinitionId,
                    TenantId = tenantId
                },
                () => _orchestrator.CreateInitialState(trigger),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Resumes the orchestration pass for one scheduled wakeup.
    /// </summary>
    /// <param name="wakeup">The wakeup message that names the saga instance to resume.</param>
    /// <param name="tenantId">The optional tenant identifier stored on the saga correlation.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the pass checkpoints, completes, or schedules its wakeup.</returns>
    /// <exception cref="ArgumentException">
    ///     The wakeup names another saga definition or carries a blank correlation key.
    /// </exception>
    /// <remarks>
    ///     A wakeup for an orchestration row that no longer exists is skipped, mirroring how a continuer with no
    ///     instance is skipped: a wakeup only resumes work, while a trigger starts it.
    /// </remarks>
    public async Task ResumeAsync(SagaOrchestratorWakeup wakeup, string? tenantId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wakeup);

        if (!string.Equals(wakeup.SagaDefinitionId, _orchestrator.SagaDefinitionId, StringComparison.Ordinal))
        {
            throw new ArgumentException(
                $"Saga orchestrator wakeup targets saga definition '{wakeup.SagaDefinitionId}' but this runner drives '{_orchestrator.SagaDefinitionId}'.",
                nameof(wakeup));
        }

        if (string.IsNullOrWhiteSpace(wakeup.CorrelationKey))
        {
            throw new ArgumentException("Saga orchestrator wakeup carries a blank correlation key.", nameof(wakeup));
        }

        var effectiveTenantId = !string.IsNullOrWhiteSpace(tenantId)
            ? tenantId
            : string.IsNullOrWhiteSpace(wakeup.TenantId)
                ? null
                : wakeup.TenantId;

        await RunPassAsync(
                new SagaCorrelation
                {
                    CorrelationId = wakeup.CorrelationKey,
                    SagaDefinitionId = wakeup.SagaDefinitionId,
                    TenantId = effectiveTenantId
                },
                null,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Runs one orchestration pass for the supplied correlation, creating the instance from the factory when it starts one.
    /// </summary>
    /// <param name="correlation">The saga correlation that identifies the orchestration row.</param>
    /// <param name="createInitial">
    ///     The factory that builds the initial state when no row exists, or <see langword="null" /> when the pass only resumes.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the pass checkpoints, completes, or schedules its wakeup.</returns>
    /// <remarks>
    ///     A step runs only when every step its <see cref="SagaStep{TState}.After" /> list names is
    ///     <see cref="SagaStepStatus.Completed" />, either from an earlier pass or earlier in this pass. A skipped step
    ///     keeps its checkpoint, sends no command, and adds no retry delay.
    /// </remarks>
    private async Task RunPassAsync(
        SagaCorrelation correlation,
        Func<TState>? createInitial,
        CancellationToken cancellationToken)
    {
        var gateKey = CorrelationGateKeyFor(correlation);
        var gate = AcquireCorrelationGate(gateKey);

        try
        {
            await gate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                for (var attempt = 0; attempt < MaxPassAttempts; attempt++)
                {
                    try
                    {
                        await RunPassCoreAsync(correlation, createInitial, cancellationToken).ConfigureAwait(false);
                        return;
                    }
                    catch (SagaConcurrencyException) when (attempt < MaxPassAttempts - 1)
                    {
                        // Another worker advanced the row. Reloading on the next attempt re-reads the winning
                        // checkpoints, so completed steps are skipped and an already completed saga ends the retry
                        // without invoking completion again.
                    }
                }
            }
            finally
            {
                gate.Semaphore.Release();
            }
        }
        finally
        {
            ReleaseCorrelationGate(gateKey, gate);
        }
    }

    /// <summary>
    ///     Runs one orchestration pass attempt for the supplied correlation.
    /// </summary>
    /// <param name="correlation">The saga correlation that identifies the orchestration row.</param>
    /// <param name="createInitial">
    ///     The factory that builds the initial state when no row exists, or <see langword="null" /> when the pass only resumes.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the pass checkpoints, completes, faults, or schedules its wakeup.</returns>
    private async Task RunPassCoreAsync(
        SagaCorrelation correlation,
        Func<TState>? createInitial,
        CancellationToken cancellationToken)
    {
        var ordered = SagaOrchestratorSteps.OrderSteps(_orchestrator.SagaDefinitionId, _orchestrator.Steps);

        var loaded = await _store.LoadAsync<SagaOrchestration<TState>>(correlation, cancellationToken).ConfigureAwait(false);

        if (loaded is not null && (loaded.IsCompleted || loaded.Status == SagaStatus.Faulted))
        {
            return;
        }

        using var sagaActivity = SagaTelemetry.StartSagaActivity(
            correlation.SagaDefinitionId,
            correlation.CorrelationId);

        TState state;
        List<SagaStepRecord> records;
        var version = 0;

        if (loaded is null)
        {
            if (createInitial is null)
            {
                StaleWakeup(_logger, correlation.SagaDefinitionId, correlation.CorrelationId);
                return;
            }

            state = createInitial();
            records = ordered.Select(step => new SagaStepRecord(step.Key, SagaStepStatus.Pending, null, null)).ToList();
            SagaTelemetry.RecordStarted(correlation.SagaDefinitionId, correlation.CorrelationId);
        }
        else
        {
            state = loaded.State.State;
            version = loaded.Version;

            var stored = loaded.State.Steps.ToDictionary(record => record.Key, StringComparer.Ordinal);
            records = ordered
                .Select(step => stored.TryGetValue(step.Key, out var record)
                    ? record
                    : new SagaStepRecord(step.Key, SagaStepStatus.Pending, null, null))
                .ToList();
        }

        var retryDelays = new Dictionary<string, TimeSpan>(StringComparer.Ordinal);
        string? firstHeldReason = null;
        SagaStepRecord? faultedRecord = null;
        var ranAnyStep = false;
        var indexByKey = new Dictionary<string, int>(StringComparer.Ordinal);

        for (var keyIndex = 0; keyIndex < ordered.Count; keyIndex++)
        {
            indexByKey[ordered[keyIndex].Key] = keyIndex;
        }

        for (var index = 0; index < ordered.Count; index++)
        {
            if (records[index].Status == SagaStepStatus.Completed)
            {
                continue;
            }

            if (!AreDependenciesCompleted(ordered[index], indexByKey, records))
            {
                continue;
            }

            using var stepActivity = SagaTelemetry.StartStepActivity(
                correlation.SagaDefinitionId,
                correlation.CorrelationId,
                ordered[index].Key);

            var stepCommands = new SagaCommandMediator(
                _commands,
                ExecutionIdentity.ForTenant(correlation.TenantId),
                new MediationCause(correlation.CorrelationId, ordered[index].Key, MediationCauseSource.Saga));

            var outcome = await InvokeStepAsync(ordered[index], state, stepCommands, cancellationToken).ConfigureAwait(false);
            records[index] = ApplyOutcome(ordered[index].Key, records[index], outcome, _clock.GetUtcNow());
            ranAnyStep = true;

            if (outcome is StepOutcome.Completed)
            {
                SagaTelemetry.RecordStepCompleted(
                    correlation.SagaDefinitionId,
                    correlation.CorrelationId,
                    ordered[index].Key);
            }
            else if (outcome is StepOutcome.Held held)
            {
                retryDelays[ordered[index].Key] = NormalizeRetryAfter(held.RetryAfter);
                firstHeldReason ??= records[index].Reason;
            }
            else if (outcome is StepOutcome.Failed failed)
            {
                retryDelays[ordered[index].Key] = NormalizeRetryAfter(failed.RetryAfter);
                firstHeldReason ??= records[index].Reason;
            }
            else if (outcome is StepOutcome.Faulted)
            {
                faultedRecord = records[index];
            }

            // Held and failed checkpoints stay Running until the wakeup is scheduled after the step loop. The
            // final held save after scheduling sets Held, so a scheduling failure never persists a saga as held
            // with no wakeup that could resume it.
            var checkpointStatus = outcome switch
            {
                StepOutcome.Faulted => SagaStatus.Faulted,
                _ => SagaStatus.Running
            };

            await _store.SaveAsync(
                    new SagaSaveItem<SagaOrchestration<TState>>(correlation, new SagaOrchestration<TState>(state, records), version)
                    {
                        Status = checkpointStatus,
                        StatusReason = checkpointStatus == SagaStatus.Running ? null : records[index].Reason
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            version++;

            if (faultedRecord is not null)
            {
                break;
            }
        }

        if (faultedRecord is not null)
        {
            await _scheduler.CancelScheduledAsync(ScheduleKeyFor(correlation), cancellationToken).ConfigureAwait(false);
            SagaTelemetry.RecordFaulted(
                correlation.SagaDefinitionId,
                correlation.CorrelationId,
                faultedRecord.Reason ?? $"Step '{faultedRecord.Key}' faulted.");
            return;
        }

        var openIndexes = Enumerable
            .Range(0, ordered.Count)
            .Where(index => records[index].Status != SagaStepStatus.Completed)
            .ToArray();

        if (openIndexes.Length == 0)
        {
            if (!ranAnyStep)
            {
                // Persist the all-completed checkpoint before the completion command runs, so a crash or a lost
                // save-and-complete race reloads a row whose steps are done and only the completion remains.
                await _store.SaveAsync(
                        new SagaSaveItem<SagaOrchestration<TState>>(correlation, new SagaOrchestration<TState>(state, records), version),
                        cancellationToken)
                    .ConfigureAwait(false);
                version++;
            }

            var completionCommands = new SagaCommandMediator(
                _commands,
                ExecutionIdentity.ForTenant(correlation.TenantId),
                new MediationCause(correlation.CorrelationId, "complete", MediationCauseSource.Saga));

            await RootMediationScope.RunAsync(
                    () => _orchestrator.CompleteAsync(state, completionCommands, cancellationToken),
                    cancellationToken)
                .ConfigureAwait(false);

            await _store.SaveAndCompleteAsync(
                    new SagaSaveItem<SagaOrchestration<TState>>(correlation, new SagaOrchestration<TState>(state, records), version),
                    cancellationToken)
                .ConfigureAwait(false);

            await _scheduler.CancelScheduledAsync(ScheduleKeyFor(correlation), cancellationToken).ConfigureAwait(false);
            SagaTelemetry.RecordCompleted(correlation.SagaDefinitionId, correlation.CorrelationId);
            return;
        }

        var firstReason = firstHeldReason ?? records[openIndexes[0]].Reason;
        var retryAfter = retryDelays.Count > 0 ? retryDelays.Values.Min() : DefaultStepRetryDelay;

        var wakeup = new SagaOrchestratorWakeup(
            correlation.SagaDefinitionId,
            correlation.CorrelationId,
            correlation.TenantId);

        // Schedule before the held save: a scheduling failure then leaves the saga in its previous state instead
        // of persisted as held with no wakeup that could resume it. A save failure after scheduling only leaves a
        // wakeup that reloads and re-runs the pass, which is safe.
        await _scheduler.ScheduleAfterAsync(wakeup, retryAfter, ScheduleKeyFor(correlation), cancellationToken).ConfigureAwait(false);

        await _store.SaveAsync(
                new SagaSaveItem<SagaOrchestration<TState>>(correlation, new SagaOrchestration<TState>(state, records), version)
                {
                    Status = SagaStatus.Held,
                    StatusReason = firstReason
                },
                cancellationToken)
            .ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(firstReason))
        {
            SagaTelemetry.RecordHeld(correlation.SagaDefinitionId, correlation.CorrelationId, firstReason);
        }
    }

    /// <summary>
    ///     Determines whether every step the supplied step runs after is completed in the current checkpoint list.
    /// </summary>
    /// <param name="step">The workflow step whose dependencies are checked.</param>
    /// <param name="indexByKey">The ordered step indexes keyed by step key.</param>
    /// <param name="records">The checkpoints aligned with the ordered steps, including completions from this pass.</param>
    /// <returns>
    ///     <see langword="true" /> when every <see cref="SagaStep{TState}.After" /> dependency is
    ///     <see cref="SagaStepStatus.Completed" />; otherwise, <see langword="false" />.
    /// </returns>
    private static bool AreDependenciesCompleted(
        SagaStep<TState> step,
        Dictionary<string, int> indexByKey,
        List<SagaStepRecord> records)
    {
        ArgumentNullException.ThrowIfNull(step);
        ArgumentNullException.ThrowIfNull(indexByKey);
        ArgumentNullException.ThrowIfNull(records);

        foreach (var dependency in step.After ?? [])
        {
            if (!indexByKey.TryGetValue(dependency, out var dependencyIndex)
                || records[dependencyIndex].Status != SagaStepStatus.Completed)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Runs one step inside its own root mediation and maps a step fault to a failed outcome.
    /// </summary>
    /// <param name="step">The workflow step to run.</param>
    /// <param name="state">The orchestrator state mutated in place by the step.</param>
    /// <param name="commands">The command mediator that stamps the saga tenant and cause on every send.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The reported outcome, or a failed outcome when the step threw.</returns>
    /// <remarks>
    ///     The filtered catch takes every exception but cancellation, because a step body is application code that may throw any exception type, and the
    ///     orchestrator contract maps every such fault to a failed step with a default retry instead of failing the
    ///     pass. The fault is logged with its step key and saga definition. Cancellation is never mapped: a cancelled
    ///     pass propagates so the caller retry resumes it.
    /// </remarks>
    private async Task<StepOutcome> InvokeStepAsync(
        SagaStep<TState> step,
        TState state,
        ICommandMediator commands,
        CancellationToken cancellationToken)
    {
        StepOutcome? outcome = null;

        try
        {
            await RootMediationScope.RunAsync(
                    async () =>
                    {
                        outcome = await step.RunAsync(state, commands, cancellationToken).ConfigureAwait(false);
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception stepFault) when (stepFault is not OperationCanceledException)
        {
            StepFault(_logger, step.Key, _orchestrator.SagaDefinitionId, stepFault);

            return new StepOutcome.Failed(stepFault, DefaultStepRetryDelay);
        }

        if (outcome is null)
        {
            var missing = new InvalidOperationException(
                $"Saga orchestrator step '{step.Key}' for saga definition '{_orchestrator.SagaDefinitionId}' returned no outcome.");

            StepFault(_logger, step.Key, _orchestrator.SagaDefinitionId, missing);

            return new StepOutcome.Failed(missing, DefaultStepRetryDelay);
        }

        return outcome;
    }

    /// <summary>
    ///     Folds one step outcome into its checkpoint record.
    /// </summary>
    /// <param name="stepKey">The stable step key that names the checkpoint.</param>
    /// <param name="record">The checkpoint record from the previous attempt.</param>
    /// <param name="outcome">The outcome reported by this attempt.</param>
    /// <param name="completedAt">The UTC timestamp when a completed step finished.</param>
    /// <returns>The checkpoint record for this attempt.</returns>
    private static SagaStepRecord ApplyOutcome(string stepKey, SagaStepRecord record, StepOutcome outcome, DateTimeOffset completedAt)
    {
        return outcome switch
        {
            StepOutcome.Completed => record with
            {
                Status = SagaStepStatus.Completed,
                Reason = null,
                CompletedAt = completedAt
            },
            StepOutcome.Held held => record with
            {
                Status = SagaStepStatus.Held,
                Reason = string.IsNullOrWhiteSpace(held.Reason) ? $"Step '{stepKey}' is held." : held.Reason,
                CompletedAt = record.CompletedAt
            },
            StepOutcome.Failed failed => record with
            {
                Status = SagaStepStatus.Failed,
                Reason = FailedReason(stepKey, failed),
                CompletedAt = record.CompletedAt
            },
            StepOutcome.Faulted faulted => record with
            {
                Status = SagaStepStatus.Faulted,
                Reason = FaultedReason(stepKey, faulted),
                CompletedAt = record.CompletedAt
            },
            _ => throw new InvalidOperationException(
                $"Saga orchestrator step '{stepKey}' reported an unknown outcome '{outcome.GetType().FullName}'.")
        };
    }

    /// <summary>
    ///     Reports the failure reason for one failed step, falling back to the step key when the error carries no message.
    /// </summary>
    /// <param name="stepKey">The stable step key that failed.</param>
    /// <param name="failed">The failed outcome reported by the attempt.</param>
    /// <returns>The reason persisted as the saga status reason.</returns>
    private static string FailedReason(string stepKey, StepOutcome.Failed failed)
    {
        var message = failed.Error?.Message;

        return string.IsNullOrWhiteSpace(message) ? $"Step '{stepKey}' failed." : message;
    }

    /// <summary>
    ///     Reports the fault reason for one faulted step, preferring the explicit reason and falling back to the
    ///     error message, then to the step key.
    /// </summary>
    /// <param name="stepKey">The stable step key that faulted.</param>
    /// <param name="faulted">The faulted outcome reported by the attempt.</param>
    /// <returns>The reason persisted as the saga status reason.</returns>
    private static string FaultedReason(string stepKey, StepOutcome.Faulted faulted)
    {
        if (!string.IsNullOrWhiteSpace(faulted.Reason))
        {
            return faulted.Reason;
        }

        var message = faulted.Error?.Message;

        return string.IsNullOrWhiteSpace(message) ? $"Step '{stepKey}' faulted." : message;
    }

    /// <summary>
    ///     Maps a step retry delay to a schedulable delay. A zero or negative delay would wake the saga immediately
    ///     or be rejected by the scheduler after the held checkpoint already saved, so it falls back to the default
    ///     retry delay instead.
    /// </summary>
    /// <param name="retryAfter">The delay the step reported.</param>
    /// <returns>The delay to schedule, always positive.</returns>
    private static TimeSpan NormalizeRetryAfter(TimeSpan retryAfter)
    {
        return retryAfter <= TimeSpan.Zero ? DefaultStepRetryDelay : retryAfter;
    }

    /// <summary>
    ///     Builds the in-process gate key for one saga correlation.
    /// </summary>
    /// <param name="correlation">The saga correlation that identifies the orchestration row.</param>
    /// <returns>The stable gate key covering tenant, saga definition, and correlation.</returns>
    private static string CorrelationGateKeyFor(SagaCorrelation correlation)
    {
        return $"{correlation.TenantId ?? string.Empty}\u001f{correlation.SagaDefinitionId}\u001f{correlation.CorrelationId}";
    }

    /// <summary>
    ///     Gets or creates the gate for one correlation and records one active waiter.
    /// </summary>
    /// <param name="key">The correlation gate key.</param>
    /// <returns>The gate registration.</returns>
    private static CorrelationGate AcquireCorrelationGate(string key)
    {
        lock (CorrelationGateSync)
        {
            if (!CorrelationGates.TryGetValue(key, out var gate))
            {
                gate = new CorrelationGate();
                CorrelationGates[key] = gate;
            }

            gate.WaiterCount++;
            return gate;
        }
    }

    /// <summary>
    ///     Removes one waiter registration and disposes an unused gate.
    /// </summary>
    /// <param name="key">The correlation gate key.</param>
    /// <param name="gate">The gate registration to release.</param>
    private static void ReleaseCorrelationGate(string key, CorrelationGate gate)
    {
        lock (CorrelationGateSync)
        {
            gate.WaiterCount--;

            if (gate.WaiterCount == 0 && CorrelationGates.Remove(key))
            {
                gate.Semaphore.Dispose();
            }
        }
    }

    /// <summary>
    ///     Builds the stable schedule key for one orchestration row so a later pass supersedes the pending wakeup.
    /// </summary>
    /// <param name="correlation">The saga correlation that identifies the orchestration row.</param>
    /// <returns>The stable schedule key for wakeup scheduling and cancellation.</returns>
    private static string ScheduleKeyFor(SagaCorrelation correlation)
    {
        return $"saga-orchestrator:{correlation.TenantId ?? string.Empty}:{correlation.SagaDefinitionId}:{correlation.CorrelationId}";
    }

    /// <summary>
    ///     Writes the step fault event when a logger is present.
    /// </summary>
    /// <param name="logger">The optional logger used for step fault diagnostics.</param>
    /// <param name="stepKey">The stable step key that faulted.</param>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the orchestration.</param>
    /// <param name="stepFault">The fault that stopped the step.</param>
    private static void StepFault(
        ILogger<SagaOrchestratorRunner<TState, TTrigger>>? logger,
        string stepKey,
        string sagaDefinitionId,
        Exception? stepFault)
    {
        if (logger is null)
        {
            return;
        }

        StepFaultMessage(logger, stepKey, sagaDefinitionId, stepFault);
    }

    /// <summary>
    ///     Writes the stale wakeup event when a logger is present.
    /// </summary>
    /// <param name="logger">The optional logger used for stale wakeup diagnostics.</param>
    /// <param name="sagaDefinitionId">The saga definition identifier named by the wakeup.</param>
    /// <param name="correlationKey">The correlation key named by the wakeup.</param>
    private static void StaleWakeup(
        ILogger<SagaOrchestratorRunner<TState, TTrigger>>? logger,
        string sagaDefinitionId,
        string correlationKey)
    {
        if (logger is null)
        {
            return;
        }

        StaleWakeupMessage(logger, sagaDefinitionId, correlationKey, null);
    }

    /// <summary>
    ///     Tracks one correlation semaphore and its active waiters.
    /// </summary>
    private sealed class CorrelationGate
    {
        /// <summary>
        ///     Gets the semaphore that serializes passes for one saga correlation.
        /// </summary>
        internal SemaphoreSlim Semaphore { get; } = new(1, 1);

        /// <summary>
        ///     Gets or sets the number of active owners and waiters.
        /// </summary>
        internal int WaiterCount { get; set; }
    }

    /// <summary>
    ///     Wraps the command mediator so every participant and completion command runs as a clean root mediation
    ///     carrying the saga tenant and a <see cref="MediationCauseSource.Saga" /> cause, instead of inheriting the
    ///     ambient identity of the delivery that triggered the pass.
    /// </summary>
    private sealed class SagaCommandMediator : ICommandMediator
    {
        /// <summary>
        ///     The wrapped command mediator that performs the sends.
        /// </summary>
        private readonly ICommandMediator _inner;

        /// <summary>
        ///     The identity stamped on every send: the saga correlation tenant.
        /// </summary>
        private readonly ExecutionIdentity _identity;

        /// <summary>
        ///     The cause stamped on every send: the saga correlation caused by the step or completion.
        /// </summary>
        private readonly MediationCause _cause;

        /// <summary>
        ///     Initializes a new instance of the <see cref="SagaCommandMediator" /> class.
        /// </summary>
        /// <param name="inner">The wrapped command mediator that performs the sends.</param>
        /// <param name="identity">The identity stamped on every send.</param>
        /// <param name="cause">The cause stamped on every send.</param>
        internal SagaCommandMediator(ICommandMediator inner, ExecutionIdentity identity, MediationCause cause)
        {
            ArgumentNullException.ThrowIfNull(inner);
            ArgumentNullException.ThrowIfNull(identity);
            ArgumentNullException.ThrowIfNull(cause);

            _inner = inner;
            _identity = identity;
            _cause = cause;
        }

        /// <inheritdoc />
        public Task SendAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            return _inner.SendAsync(command, Stamp(commandMediationSettings), cancellationToken);
        }

        /// <inheritdoc />
        public Task<TCommandResult> SendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            return _inner.SendAsync(command, Stamp(commandMediationSettings), cancellationToken);
        }

        /// <inheritdoc />
        public Task<MediationResult> TrySendAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            return _inner.TrySendAsync(command, Stamp(commandMediationSettings), cancellationToken);
        }

        /// <inheritdoc />
        public Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(
            ICommand<TCommandResult> command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            return _inner.TrySendAsync(command, Stamp(commandMediationSettings), cancellationToken);
        }

        /// <inheritdoc />
        public Task<MediationDecision> EvaluateAsync(
            ICommand command,
            CommandMediationSettings? commandMediationSettings = null,
            CancellationToken cancellationToken = default)
        {
            return _inner.EvaluateAsync(command, Stamp(commandMediationSettings), cancellationToken);
        }

        /// <summary>
        ///     Merges caller settings with the saga identity and cause, keeping caller routing and items and letting
        ///     an explicit caller identity or cause win over the stamp.
        /// </summary>
        /// <param name="settings">The settings the step supplied, when any.</param>
        /// <returns>The settings passed to the wrapped mediator.</returns>
        private CommandMediationSettings Stamp(CommandMediationSettings? settings)
        {
            var stamped = new CommandMediationSettings
            {
                Identity = settings?.Identity ?? _identity,
                Cause = settings?.Cause ?? _cause,
                Routing = settings?.Routing ?? new CommandRoutingSettings()
            };

            if (settings is not null)
            {
                foreach (var item in settings.Items)
                {
                    stamped.Items[item.Key] = item.Value;
                }
            }

            return stamped;
        }
    }
}
