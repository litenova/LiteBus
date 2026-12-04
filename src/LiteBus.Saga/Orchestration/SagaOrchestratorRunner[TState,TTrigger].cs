using System.Collections.Generic;
using System.Linq;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging;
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
///     A step whose dependency is not <see cref="SagaStepStatus.Completed" /> is skipped in the pass: its checkpoint
///     stays as it was, no command is sent, and it adds no retry delay of its own. Steps without dependencies still
///     run in the same pass.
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

        await RunPassAsync(
                new SagaCorrelation
                {
                    CorrelationId = wakeup.CorrelationKey,
                    SagaDefinitionId = wakeup.SagaDefinitionId,
                    TenantId = tenantId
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

            var outcome = await InvokeStepAsync(ordered[index], state, cancellationToken).ConfigureAwait(false);
            records[index] = ApplyOutcome(ordered[index].Key, records[index], outcome, _clock.GetUtcNow());

            if (outcome is StepOutcome.Completed)
            {
                SagaTelemetry.RecordStepCompleted(
                    correlation.SagaDefinitionId,
                    correlation.CorrelationId,
                    ordered[index].Key);
            }
            else if (outcome is StepOutcome.Held held)
            {
                retryDelays[ordered[index].Key] = held.RetryAfter;
            }
            else if (outcome is StepOutcome.Failed failed)
            {
                retryDelays[ordered[index].Key] = failed.RetryAfter;
                SagaTelemetry.RecordFaulted(
                    correlation.SagaDefinitionId,
                    correlation.CorrelationId,
                    records[index].Reason ?? $"Step '{ordered[index].Key}' failed.");
            }

            await _store.SaveAsync(
                    new SagaSaveItem<SagaOrchestration<TState>>(correlation, new SagaOrchestration<TState>(state, records), version),
                    cancellationToken)
                .ConfigureAwait(false);
            version++;
        }

        var openIndexes = Enumerable
            .Range(0, ordered.Count)
            .Where(index => records[index].Status != SagaStepStatus.Completed)
            .ToArray();

        if (openIndexes.Length == 0)
        {
            await RootMediationScope.RunAsync(
                    () => _orchestrator.CompleteAsync(state, _commands, cancellationToken),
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

        var firstReason = records[openIndexes[0]].Reason;
        var retryAfter = retryDelays.Count > 0 ? retryDelays.Values.Min() : DefaultStepRetryDelay;

        var wakeup = new SagaOrchestratorWakeup(correlation.SagaDefinitionId, correlation.CorrelationId);

        await _store.SaveAsync(
                new SagaSaveItem<SagaOrchestration<TState>>(correlation, new SagaOrchestration<TState>(state, records), version)
                {
                    Status = SagaStatus.Held,
                    StatusReason = firstReason
                },
                cancellationToken)
            .ConfigureAwait(false);

        await _scheduler.ScheduleAfterAsync(wakeup, retryAfter, ScheduleKeyFor(correlation), cancellationToken).ConfigureAwait(false);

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
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The reported outcome, or a failed outcome when the step threw.</returns>
    /// <remarks>
    ///     The filtered catch takes every exception but cancellation, because a step body is application code that may throw any exception type, and the
    ///     orchestrator contract maps every such fault to a failed step with a default retry instead of failing the
    ///     pass. The fault is logged with its step key and saga definition. Cancellation is never mapped: a cancelled
    ///     pass propagates so the caller retry resumes it.
    /// </remarks>
    private async Task<StepOutcome> InvokeStepAsync(SagaStep<TState> step, TState state, CancellationToken cancellationToken)
    {
        StepOutcome? outcome = null;

        try
        {
            await RootMediationScope.RunAsync(
                    async () =>
                    {
                        outcome = await step.RunAsync(state, _commands, cancellationToken).ConfigureAwait(false);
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
}
