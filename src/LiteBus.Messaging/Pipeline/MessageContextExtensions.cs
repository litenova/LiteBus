using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Pipeline;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Messaging;

/// <summary>
///     Runs pipeline decision, pre-handler, post-handler, error, and completion stages for mediation strategies.
/// </summary>
/// <remarks>
///     Mediation strategies compose the stages through these methods, with the same ordering, answer, suppression,
///     and completion guarantees as the shipped strategies.
/// </remarks>
public static class MessageContextExtensions
{
    /// <summary>
    ///     Runs the stages that precede the main handler, in the order the framework fixes: guards, then validators,
    ///     then shortcuts, then pre-handlers.
    /// </summary>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the pre-stage handlers.</param>
    /// <param name="message">Message being mediated.</param>
    /// <param name="cancellationToken">Cancels stage execution before the pipeline completes.</param>
    /// <returns>
    ///     Decision from the first guard, validator, or shortcut that ended the mediation, or
    ///     <see cref="PipelineDecision.Continue" /> when every stage let it proceed. Nothing after a decision runs.
    /// </returns>
    /// <remarks>
    ///     Stage order is fixed as guards, validators, shortcuts, then pre-handlers, and priority cannot reorder it.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" /> or <paramref name="message" /> is <see langword="null" />.
    /// </exception>
    public static async Task<PipelineDecision> RunAsyncPreStages(
        this IMessageDependencies messageDependencies,
        object message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);

        ArgumentNullException.ThrowIfNull(message);

        var messageType = message.GetType();

        // The order is the order PreStage declares its members, so the declared order is the executed one rather
        // than something a hand-written call sequence has to keep in step.
        foreach (var stage in PipelineContracts.StagesInOrder)
        {
            if (!messageDependencies.HasPreStageHandlers(stage))
            {
                continue;
            }

            var startedAt = Stopwatch.GetTimestamp();
            using var stageActivity = MediationTelemetry.StartStage(stage, messageType);

            // Only a harness or a Try call installs a capture, so this is a dictionary miss on every ordinary
            // mediation. Read through the non-throwing accessor: this method is public, and a custom strategy that
            // has not opened an ambient scope must not start failing here.
            var capturing = AmbientExecutionContext.GetCurrentOrDefault();

            if (capturing is not null)
            {
                MediationEndingCapture.RecordStage(capturing, stage);
            }

            var decision = PipelineContracts.AggregationFor(stage) == StageAggregation.CollectFailures
                ? await messageDependencies.RunAsyncCollectingStage(stage, message, cancellationToken)
                    .ConfigureAwait(false)
                : await messageDependencies.RunStage(stage, message, cancellationToken).ConfigureAwait(false);

            MediationTelemetry.RecordStage(
                stage,
                messageType,
                Stopwatch.GetElapsedTime(startedAt),
                decision);

            if (decision.StopsPipeline)
            {
                return decision;
            }
        }

        return PipelineDecision.Continue;
    }

    /// <summary>
    ///     Runs the stages that decide whether a message may proceed, without running the stages that act on it.
    /// </summary>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the pre-stage handlers.</param>
    /// <param name="message">Message being evaluated.</param>
    /// <param name="cancellationToken">Cancels guard and validator evaluation before a decision completes.</param>
    /// <returns>
    ///     Decision from the first stage that would stop the message, or <see cref="PipelineDecision.Continue" /> when
    ///     nothing objects.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" /> or <paramref name="message" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     Runs guards then validators, in the same fixed order as the full pipeline, and stops there. Shortcuts and
    ///     pre-handlers do not run: the idempotency shortcut would claim a key and a pre-handler would do work, so
    ///     running either would act on a message the caller only asked about.
    /// </remarks>
    public static async Task<PipelineDecision> RunAsyncDecisionStages(
        this IMessageDependencies messageDependencies,
        object message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);

        foreach (var stage in PipelineContracts.DecisionStagesInOrder)
        {
            if (!messageDependencies.HasPreStageHandlers(stage))
            {
                continue;
            }

            var decision = PipelineContracts.AggregationFor(stage) == StageAggregation.CollectFailures
                ? await messageDependencies.RunAsyncCollectingStage(stage, message, cancellationToken)
                    .ConfigureAwait(false)
                : await messageDependencies.RunStage(stage, message, cancellationToken).ConfigureAwait(false);

            if (decision.StopsPipeline)
            {
                return decision;
            }
        }

        return PipelineDecision.Continue;
    }

    /// <summary>
    ///     Runs every handler of one stage and gathers the failures they reported into a single decision.
    /// </summary>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the pre-stage handlers.</param>
    /// <param name="stage">Stage whose handlers run and collect failures.</param>
    /// <param name="message">Message being mediated.</param>
    /// <param name="cancellationToken">Cancels validator invocation before every failure is collected.</param>
    /// <returns>
    ///     Decision carrying every failure the stage collected, or <see cref="PipelineDecision.Continue" /> when it found none.
    /// </returns>
    /// <remarks>
    ///     Validation is the only stage declaring <see cref="StageAggregation.CollectFailures" />, so the decision built
    ///     here reports <see cref="MediationOutcome.Invalid" />. A second collecting stage would have to decide what it
    ///     produces before reusing this.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" /> or <paramref name="message" /> is <see langword="null" />.
    /// </exception>
    private static async Task<PipelineDecision> RunAsyncCollectingStage(
        this IMessageDependencies messageDependencies,
        PreStage stage,
        object message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(message);

        if (!messageDependencies.HasPreStageHandlers(stage))
        {
            return PipelineDecision.Continue;
        }

        List<ValidationFailure>? failures = null;
        Type? rejectedBy = null;

        foreach (var handler in messageDependencies.IndirectPreStageHandlers)
        {
            (failures, rejectedBy) = await CollectFailuresAsync(handler, stage, message, failures, rejectedBy, cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var handler in messageDependencies.PreStageHandlers)
        {
            (failures, rejectedBy) = await CollectFailuresAsync(handler, stage, message, failures, rejectedBy, cancellationToken)
                .ConfigureAwait(false);
        }

        return failures is null ? PipelineDecision.Continue : PipelineDecision.Invalid(failures, rejectedBy);
    }

    /// <summary>
    ///     Turns a refusal into the result the caller receives, or raises when no mapper covers the message.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of result the message produces.</typeparam>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the registered refusal mappers.</param>
    /// <param name="message">Message that was refused.</param>
    /// <param name="decision">Refusal produced by a guard, a shortcut, or the validator stage.</param>
    /// <returns>The result the caller receives in place of the one the main handler would have produced.</returns>
    /// <exception cref="LiteBusMessageDeniedException">A guard or a shortcut denied and no mapper covers the message.</exception>
    /// <exception cref="LiteBusMessageInvalidException">
    ///     The validator stage reported failures and no mapper covers the message.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" /> or <paramref name="message" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="PipelineContractException">
    ///     More than one mapper is registered at the same level of specificity.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="decision" /> is not a refusal. Only a denial and a validation failure reach a mapper.
    /// </exception>
    /// <remarks>
    ///     A mapper registered for the concrete message type wins over one registered for a base type or interface.
    /// </remarks>
    [RequiresUnreferencedCode("Pipeline dispatch closes handler contracts over registered message types.")]
    public static TMessageResult ResolveRefusalResult<TMessageResult>(
        this IMessageDependencies messageDependencies,
        object message,
        PipelineDecision decision)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(message);

        // An answering shortcut carries the result it answered with, so routing one through a mapper would replace
        // a value the caller was already owed. A denying shortcut reaches here as a refusal like a guard denial.
        // Checked here rather than deeper, where it would surface as a puzzling cast.
        if (!decision.IsRefusal)
        {
            throw new ArgumentException(
                $"A '{decision.Outcome}' decision is not a refusal, so no refusal mapper applies to it. Test "
                + $"{nameof(PipelineDecision.IsRefusal)} first, and read the result from "
                + $"{nameof(PipelineDecision.ResolveResult)} for an answered decision.",
                nameof(decision));
        }

        var mapper = SelectRefusalMapper<TMessageResult>(messageDependencies.RefusalMappers, message)
                     ?? SelectRefusalMapper<TMessageResult>(messageDependencies.IndirectRefusalMappers, message);

        if (mapper is null)
        {
            throw decision.CreateRefusalException(message.GetType());
        }

        var mapped = PipelineHandlerInvoker.InvokeRefusalMapper(
            mapper.Value.Handler.Value,
            mapper.Value.Descriptor,
            message,
            decision.ToRefusal());

        return (TMessageResult) mapped!;
    }

    /// <summary>
    ///     Turns a classified refusal into the result the caller receives, or raises when no mapper covers the message.
    /// </summary>
    /// <typeparam name="TMessageResult">The type of result the message produces.</typeparam>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the registered refusal mappers.</param>
    /// <param name="message">Message that was refused.</param>
    /// <param name="refusal">Refusal a classifier returned for a fault a stage raised.</param>
    /// <param name="cause">The fault the classifier recognized, kept as the inner exception when no mapper applies.</param>
    /// <returns>The result the caller receives in place of the one the main handler would have produced.</returns>
    /// <exception cref="LiteBusMessageDeniedException">A denial was classified and no mapper covers the message.</exception>
    /// <exception cref="LiteBusMessageInvalidException">
    ///     An invalid refusal was classified and no mapper covers the message.
    /// </exception>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" /> or <paramref name="message" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="PipelineContractException">
    ///     More than one mapper is registered at the same level of specificity.
    /// </exception>
    /// <remarks>
    ///     A mapper registered for the concrete message type wins over one registered for a base type or interface.
    /// </remarks>
    [RequiresUnreferencedCode("Pipeline dispatch closes handler contracts over registered message types.")]
    public static TMessageResult ResolveRefusalResult<TMessageResult>(
        this IMessageDependencies messageDependencies,
        object message,
        Refusal refusal,
        Exception? cause = null)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(message);

        var mapper = SelectRefusalMapper<TMessageResult>(messageDependencies.RefusalMappers, message)
                     ?? SelectRefusalMapper<TMessageResult>(messageDependencies.IndirectRefusalMappers, message);

        if (mapper is null)
        {
            throw refusal.CreateException(message.GetType(), cause);
        }

        var mapped = PipelineHandlerInvoker.InvokeRefusalMapper(
            mapper.Value.Handler.Value,
            mapper.Value.Descriptor,
            message,
            refusal);

        return (TMessageResult) mapped!;
    }

    private static LazyHandler<IMessageRefusalMapper, IRefusalMapperDescriptor>? SelectRefusalMapper<TMessageResult>(
        ILazyHandlerCollection<IMessageRefusalMapper, IRefusalMapperDescriptor> mappers,
        object message)
    {
        LazyHandler<IMessageRefusalMapper, IRefusalMapperDescriptor>? selected = null;

        foreach (var mapper in mappers)
        {
            if (!mapper.Descriptor.MessageResultType.IsAssignableTo(typeof(TMessageResult)))
            {
                continue;
            }

            if (selected is not null)
            {
                throw new PipelineContractException(
                    $"'{message.GetType().Name}' has more than one refusal mapper producing "
                    + $"'{typeof(TMessageResult).Name}' registered at the same level: "
                    + $"'{selected.Value.Descriptor.HandlerType.Name}' and '{mapper.Descriptor.HandlerType.Name}'. "
                    + "Which one applied would depend on assembly scanning order, so remove one, or register the one "
                    + "that should win against the concrete message type so it takes precedence.");
            }

            selected = mapper;
        }

        return selected;
    }

    /// <summary>
    ///     Offers a fault to the registered error handlers, and rethrows it when none of them recovers.
    /// </summary>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the error handlers.</param>
    /// <param name="message">The message being mediated.</param>
    /// <param name="messageResult">Whatever result existed when the fault happened, for handlers to inspect.</param>
    /// <param name="failure">The exception that ended the mediation.</param>
    /// <param name="executionContext">The execution context the mediation is running under.</param>
    /// <returns>
    ///     The error context the handlers saw, carrying whether one of them recovered and what it recovered with.
    /// </returns>
    /// <remarks>
    ///     The original stack is preserved through <see cref="ExceptionDispatchInfo" />, captured here so no caller has
    ///     to remember to. With no error handler registered, or with every handler leaving the outcome unhandled, the
    ///     fault is rethrown rather than being swallowed by the stage that observed it.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" />, <paramref name="message" />, <paramref name="failure" />, or
    ///     <paramref name="executionContext" /> is <see langword="null" />.
    /// </exception>
    public static async Task<MessageErrorContext> RunAsyncErrorHandlers(
        this IMessageDependencies messageDependencies,
        object message,
        object? messageResult,
        Exception failure,
        IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(failure);
        ArgumentNullException.ThrowIfNull(executionContext);

        // Capturing here rather than at each call site is what stops a strategy rethrowing without the original stack.
        var exceptionDispatchInfo = ExceptionDispatchInfo.Capture(failure);

        using var scope = AmbientExecutionContext.CreateScope(executionContext);

        if (messageDependencies.ErrorHandlers.Count + messageDependencies.IndirectErrorHandlers.Count == 0)
        {
            exceptionDispatchInfo.Throw();
        }

        var context = new MessageErrorContext
        {
            Message = message,
            Exception = exceptionDispatchInfo.SourceException,
            MessageResult = messageResult
        };

        foreach (var errorHandler in messageDependencies.IndirectErrorHandlers)
        {
            await PipelineHandlerInvoker
                .InvokeErrorHandlerAsync(errorHandler.Handler.Value, context, executionContext.CancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var errorHandler in messageDependencies.ErrorHandlers)
        {
            await PipelineHandlerInvoker
                .InvokeErrorHandlerAsync(errorHandler.Handler.Value, context, executionContext.CancellationToken)
                .ConfigureAwait(false);
        }

        if (context.Outcome == MessageErrorOutcome.Unhandled)
        {
            exceptionDispatchInfo.Throw();
        }

        return context;
    }

    /// <summary>
    ///     Runs registered post-handlers after the main handler, in registration order.
    /// </summary>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the post-handlers.</param>
    /// <param name="message">Message that was handled.</param>
    /// <param name="messageResult">Result produced by the main handler, when it ran.</param>
    /// <param name="cancellationToken">Cancels a post-handler invocation still running.</param>
    /// <returns>Completes when every post-handler that was not suppressed has run.</returns>
    /// <remarks>
    ///     Suppression is re-checked before each handler, so a post-handler that calls
    ///     <see cref="IExecutionContext.SuppressPostHandlers" /> stops the ones that have not run yet.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" /> or <paramref name="message" /> is <see langword="null" />.
    /// </exception>
    public static async Task RunAsyncPostHandlers(
        this IMessageDependencies messageDependencies,
        object message,
        object? messageResult,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(message);

        var executionContext = AmbientExecutionContext.GetCurrentOrDefault();

        foreach (var postHandler in messageDependencies.PostHandlers)
        {
            if (executionContext?.PostHandlersSuppressed == true)
            {
                return;
            }

            await PipelineHandlerInvoker
                .InvokePostHandlerAsync(postHandler.Handler.Value, postHandler.Descriptor, message, messageResult, cancellationToken)
                .ConfigureAwait(false);
        }

        foreach (var postHandler in messageDependencies.IndirectPostHandlers)
        {
            if (executionContext?.PostHandlersSuppressed == true)
            {
                return;
            }

            await PipelineHandlerInvoker
                .InvokePostHandlerAsync(postHandler.Handler.Value, postHandler.Descriptor, message, messageResult, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Runs completion handlers for a mediation that has ended, on every outcome path.
    /// </summary>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the completion handlers.</param>
    /// <param name="context">Completion context describing how the mediation ended.</param>
    /// <returns>Completes after every completion handler has run; faults propagate as the remarks describe.</returns>
    /// <remarks>
    ///     Handlers run in ascending <see cref="HandlerPriorityAttribute" /> order across direct and indirect
    ///     registrations. The stage is not cancellable: handlers receive <see cref="CancellationToken.None" />. Every
    ///     handler runs even when an earlier one faults. When no exception ended the mediation, a
    ///     <see cref="MessageFaultException" /> among the faults propagates ahead of earlier faults, other faults attach
    ///     to the propagating fault under <see cref="MediationExceptionData.SuppressedCompletionFaults" />, and every
    ///     fault propagates in an <see cref="AggregateException" /> when the propagating fault carries read-only data.
    ///     When an exception already ended the mediation, completion faults append to it under the same key.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" /> or <paramref name="context" /> is <see langword="null" />.
    /// </exception>
    public static async Task RunAsyncCompletionHandlers(
        this IMessageDependencies messageDependencies,
        MessageCompletionContext context)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(context);

        if (messageDependencies.CompletionHandlers.Count == 0)
        {
            return;
        }

        var activeContext = context;
        List<Exception>? faults = null;

        foreach (var completionHandler in messageDependencies.CompletionHandlers)
        {
            var faultCountBefore = faults?.Count ?? 0;
            faults = await InvokeCompletionHandlerAsync(completionHandler, activeContext, faults).ConfigureAwait(false);

            if (activeContext.Outcome == MediationOutcome.Succeeded && faults is not null && faults.Count > faultCountBefore)
            {
                activeContext = new MessageCompletionContext
                {
                    Message = context.Message,
                    Identity = context.Identity,
                    Outcome = MediationOutcome.Failed,
                    MessageResult = context.MessageResult,
                    Exception = faults[faultCountBefore],
                    Reason = context.Reason,
                    Code = context.Code,
                    Duration = context.Duration
                };
            }
        }

        if (faults is null)
        {
            return;
        }

        if (context.Exception is not null)
        {
            AttachSuppressedFaults(context.Exception, faults);
            return;
        }

        // Running every handler first is what keeps a fault in an early handler from skipping the rest of the
        // stage, including hold release. A MessageFaultException, when one was collected, propagates ahead of
        // earlier faults so a configuration fault from a later handler is never buried behind a fault that a
        // classifier could rewrite as a refusal. Every remaining fault travels on the fault that propagates under
        // the suppressed-faults key so none of them is lost.
        var primaryIndex = faults.FindIndex(fault => fault is MessageFaultException);

        if (primaryIndex < 0)
        {
            primaryIndex = 0;
        }

        var primaryFault = faults[primaryIndex];

        if (faults.Count > 1)
        {
            if (primaryFault.Data.IsReadOnly)
            {
                throw new AggregateException(faults);
            }

            var additionalFaults = new List<Exception>(faults.Count - 1);

            for (var index = 0; index < faults.Count; index++)
            {
                if (index != primaryIndex)
                {
                    additionalFaults.Add(faults[index]);
                }
            }

            AttachSuppressedFaults(primaryFault, additionalFaults);
        }

        ExceptionDispatchInfo.Capture(primaryFault).Throw();
    }

    /// <summary>
    ///     Reports how a mediation ended to every registered completion handler.
    /// </summary>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the completion handlers.</param>
    /// <param name="message">Message that was mediated.</param>
    /// <param name="executionContext">The execution context the mediation ran under.</param>
    /// <param name="outcome">How the mediation ended.</param>
    /// <param name="failure">The exception that ended the mediation, when one did.</param>
    /// <param name="reason">The reason a decision gave for stopping the pipeline, when one did.</param>
    /// <param name="code">The machine-readable code a decision gave for stopping the pipeline, when it supplied one.</param>
    /// <param name="messageResult">The result the main handler produced, when it ran and produced one.</param>
    /// <param name="duration">How long the mediation took.</param>
    /// <returns>A task that completes once every completion handler has run.</returns>
    /// <remarks>
    ///     A post-handler may have replaced the result through <see cref="IExecutionContext.MessageResult" />; the
    ///     completion stage sees the value the caller receives. The first fault escaping the stage is offered to refusal
    ///     classifiers and then exception translators before it supersedes the ending; a recognized fault reaches the
    ///     caller as the refusal exception. With no classifier or translator registered the fault propagates unchanged.
    ///     A <see cref="MessageFaultException" /> always propagates.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" />, <paramref name="message" />, or <paramref name="executionContext" />
    ///     is <see langword="null" />.
    /// </exception>
    public static async Task RunAsyncCompletionHandlers(
        this IMessageDependencies messageDependencies,
        object message,
        IExecutionContext executionContext,
        MediationOutcome outcome,
        Exception? failure,
        string? reason,
        string? code,
        object? messageResult,
        TimeSpan duration)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(executionContext);

        if (messageDependencies.CompletionHandlers.Count == 0)
        {
            return;
        }

        var context = new MessageCompletionContext
        {
            Message = message,
            Identity = executionContext.Identity,
            Outcome = outcome,

            // A post-handler may have replaced what the caller receives, and the completion stage should see what the
            // caller actually got. Resolving it here is what stops each strategy having to remember.
            MessageResult = executionContext.MessageResult ?? messageResult,
            Exception = failure,
            Reason = reason,
            Code = code,
            Duration = duration
        };

        using (AmbientExecutionContext.CreateScope(executionContext))
        {
            try
            {
                await messageDependencies.RunAsyncCompletionHandlers(context).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // A fault escaping the completion stage is classified before it supersedes the mediation ending.
            catch (Exception completionFault)
#pragma warning restore CA1031
            {
                if (completionFault is MessageFaultException)
                {
                    // A configuration or dependency failure is never a refusal, so it is offered to neither the
                    // classifiers nor the translators.
                    throw;
                }

                // Cancellation and an already-refused ending are never classified, so the only thing offered here is
                // a genuine fault from a completion handler on a mediation no exception had ended yet.
                if (!MediationExceptionFilters.TryClassifyRefusal(
                        messageDependencies.FaultRefusalClassifiers,
                        completionFault,
                        out var refusal))
                {
                    var translated = await RefusalExceptionTranslation.TryTranslateAsync(
                        messageDependencies.RefusalExceptionTranslators,
                        completionFault,
                        executionContext.CancellationToken).ConfigureAwait(false);

                    if (!translated.HasValue)
                    {
                        throw;
                    }

                    refusal = translated.Value;
                }

                MediationEndingCapture.Record(executionContext, refusal);

                throw refusal.CreateException(message.GetType(), completionFault);
            }
        }
    }

    /// <summary>
    ///     Runs the handlers of one decision stage, indirect before direct, until one of them stops the pipeline.
    /// </summary>
    /// <param name="messageDependencies">Resolved pipeline dependencies holding the pre-stage handlers.</param>
    /// <param name="stage">Stage whose handlers run until one stops the pipeline.</param>
    /// <param name="message">Message being mediated.</param>
    /// <param name="cancellationToken">Cancels stage execution before a decision completes.</param>
    /// <returns>
    ///     The decision from the first handler that ended the mediation, or <see cref="PipelineDecision.Continue" /> when every
    ///     handler in the stage let it proceed.
    /// </returns>
    /// <remarks>
    ///     Every pre-stage role shares one descriptor collection, ordered once by priority, so a stage is a filtered
    ///     pass over it rather than a separate collection. Indirect handlers run first, matching the existing rule that
    ///     a globally registered cross-cutting concern wraps a message-specific one. The validator stage does not use
    ///     this runner, because it collects failures instead of stopping at the first.
    /// </remarks>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" /> or <paramref name="message" /> is <see langword="null" />.
    /// </exception>
    private static async Task<PipelineDecision> RunStage(
        this IMessageDependencies messageDependencies,
        PreStage stage,
        object message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(message);

        // Most messages carry no guard or shortcut at all, and a stage that holds nothing should not cost an
        // enumerator over the shared descriptor collection to discover that.
        if (!messageDependencies.HasPreStageHandlers(stage))
        {
            return PipelineDecision.Continue;
        }

        foreach (var handler in messageDependencies.IndirectPreStageHandlers)
        {
            if (handler.Descriptor.Stage != stage)
            {
                continue;
            }

            var decision = await PipelineHandlerInvoker
                .InvokePreHandlerAsync(handler.Handler.Value, handler.Descriptor, message, cancellationToken)
                .ConfigureAwait(false);

            if (decision.StopsPipeline)
            {
                return decision;
            }
        }

        foreach (var handler in messageDependencies.PreStageHandlers)
        {
            if (handler.Descriptor.Stage != stage)
            {
                continue;
            }

            var decision = await PipelineHandlerInvoker
                .InvokePreHandlerAsync(handler.Handler.Value, handler.Descriptor, message, cancellationToken)
                .ConfigureAwait(false);

            if (decision.StopsPipeline)
            {
                return decision;
            }
        }

        return PipelineDecision.Continue;
    }

    /// <summary>
    ///     Attaches completion faults to an exception, preserving any faults already attached to it.
    /// </summary>
    /// <param name="target">The exception the faults are attached to.</param>
    /// <param name="faultsToAttach">The faults to append, in the order their handlers ran.</param>
    /// <remarks>
    ///     Nothing is written when the target carries read-only data, so attaching faults never replaces the target
    ///     with a <see cref="NotSupportedException" /> raised by the data dictionary itself.
    /// </remarks>
    private static void AttachSuppressedFaults(Exception target, List<Exception> faultsToAttach)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(faultsToAttach);

        if (faultsToAttach.Count == 0 || target.Data.IsReadOnly)
        {
            return;
        }

        object? existing = target.Data.Contains(MediationExceptionData.SuppressedCompletionFaults)
            ? target.Data[MediationExceptionData.SuppressedCompletionFaults]
            : null;

        if (existing is List<Exception> existingList)
        {
            existingList.AddRange(faultsToAttach);
            return;
        }

        if (existing is IEnumerable<Exception> existingFaults)
        {
            var combined = new List<Exception>(existingFaults);
            combined.AddRange(faultsToAttach);
            target.Data[MediationExceptionData.SuppressedCompletionFaults] = combined;
            return;
        }

        if (existing is Exception existingFault)
        {
            List<Exception> combined = [existingFault];
            combined.AddRange(faultsToAttach);
            target.Data[MediationExceptionData.SuppressedCompletionFaults] = combined;
            return;
        }

        target.Data[MediationExceptionData.SuppressedCompletionFaults] = new List<Exception>(faultsToAttach);
    }

    private static async Task<List<Exception>?> InvokeCompletionHandlerAsync(
        LazyHandler<IMessageCompletionHandler, ICompletionHandlerDescriptor> completionHandler,
        MessageCompletionContext context,
        List<Exception>? faults)
    {
        try
        {
            await PipelineHandlerInvoker.InvokeCompletionHandlerAsync(
                    completionHandler.Handler.Value,
                    completionHandler.Descriptor,
                    context,
                    CancellationToken.None)
                .ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A completion handler fault is collected so later handlers still run; the caller decides whether it propagates or is attached to the ending fault.
        catch (Exception exception)
#pragma warning restore CA1031
        {
            (faults ??= []).Add(exception);
        }

        return faults;
    }

    /// <summary>
    ///     Runs one handler when it belongs to the given stage, adding whatever it reported to the collected set.
    /// </summary>
    /// <param name="handler">The pre-stage handler being considered.</param>
    /// <param name="stage">The stage being collected for; a handler from any other stage is skipped.</param>
    /// <param name="message">The message being mediated.</param>
    /// <param name="failures">The failures collected so far, or null when nothing has failed yet.</param>
    /// <param name="rejectedBy">The first validator that reported a failure, or null when none has yet.</param>
    /// <param name="cancellationToken">Cancels the validator invocation still running.</param>
    /// <returns>
    ///     The collected failures, still null when the stage has found nothing wrong, and the first validator that
    ///     reported one, which the refusal names as the validator that rejected the message.
    /// </returns>
    /// <remarks>
    ///     The list is allocated only once something fails, so a message that validates cleanly costs nothing beyond the
    ///     stage filter.
    /// </remarks>
    private static async Task<(List<ValidationFailure>? Failures, Type? RejectedBy)> CollectFailuresAsync(
        LazyHandler<IMessagePreStageHandler, IPreStageHandlerDescriptor> handler,
        PreStage stage,
        object message,
        List<ValidationFailure>? failures,
        Type? rejectedBy,
        CancellationToken cancellationToken)
    {
        if (handler.Descriptor.Stage != stage)
        {
            return (failures, rejectedBy);
        }

        var decision = await PipelineHandlerInvoker
            .InvokePreHandlerAsync(handler.Handler.Value, handler.Descriptor, message, cancellationToken)
            .ConfigureAwait(false);

        if (!decision.StopsPipeline)
        {
            return (failures, rejectedBy);
        }

        failures ??= [];
        failures.AddRange(decision.Failures);

        return (failures, rejectedBy ?? decision.DecidedBy);
    }
}
