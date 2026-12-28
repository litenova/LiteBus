using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Pipeline;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Messaging.MediationStrategies;

/// <summary>
///     Mediates a message through a single asynchronous handler and returns its result.
/// </summary>
/// <typeparam name="TMessage">Message type being mediated.</typeparam>
/// <typeparam name="TMessageResult">Result type produced by the handler.</typeparam>
/// <remarks>
///     Requires exactly one registered main handler for the message type. Runs the pre-stages and stops early when a
///     guard denies, a validator reports failures, or a shortcut answers or denies. Runs post-handlers unless the
///     pipeline suppressed them. Offers a fault to refusal classifiers and then exception translators before the error
///     handlers; a recognized fault ends the mediation as that refusal. A <see cref="MessageFaultException" /> is
///     recorded as a failure with its fault code and never becomes a refusal. A fault the recoverable filter excludes
///     bypasses the error handlers but is still recorded before completion runs, so completion never observes
///     <see cref="MediationOutcome.Succeeded" /> for a mediation that threw. When error handlers recover, the outcome
///     stays <see cref="MediationOutcome.Failed" /> and no exception is recorded. Completion handlers run on every path.
/// </remarks>
public sealed class SingleAsyncHandlerMediationStrategy<TMessage, TMessageResult>
    : IMessageMediationStrategy<TMessage, Task<TMessageResult>>
    where TMessage : notnull
{
    /// <summary>
    ///     Runs pre-stages, the single main handler, post-handlers, and error and completion stages for the message,
    ///     and returns the main handler result.
    /// </summary>
    /// <param name="message">Message being mediated.</param>
    /// <param name="messageDependencies">Resolved pipeline dependencies for the message type, including pre-stage, post, error, and completion handlers.</param>
    /// <param name="executionContext">Execution context carrying cancellation, identity, and shared mediation data.</param>
    /// <returns>Result produced by the main handler, the answering shortcut, an error handler, or a refusal mapper.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="messageDependencies" /> or <paramref name="executionContext" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="message" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="message" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard, shortcut, or classified fault denied the message and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures, or a classified fault was invalid, and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <remarks>
    ///     When a pre-stage decision stops the pipeline, the main handler never runs. Error handlers run only for a
    ///     recoverable fault that no classifier or translator recognized as a refusal.
    /// </remarks>
    public async Task<TMessageResult> Mediate(
        TMessage message,
        IMessageDependencies messageDependencies,
        IExecutionContext executionContext)
    {
        ArgumentNullException.ThrowIfNull(messageDependencies);
        ArgumentNullException.ThrowIfNull(executionContext);

        TMessageResult? messageResult = default;
        var startedAt = Stopwatch.GetTimestamp();
        using var activity = MediationTelemetry.StartMediation(message.GetType());
        var outcome = MediationOutcome.Succeeded;
        Exception? failure = null;
        string? reason = null;
        string? code = null;

        try
        {
            using (AmbientExecutionContext.CreateScope(executionContext))
            {
                var decision = await messageDependencies
                    .RunAsyncPreStages(message, executionContext.CancellationToken)
                    .ConfigureAwait(false);

                if (decision.StopsPipeline)
                {
                    outcome = decision.Outcome;
                    reason = decision.Reason;
                    code = decision.Code;

                    // Only a Try call installs a capture, so this is a dictionary miss on every ordinary mediation.
                    MediationEndingCapture.Record(executionContext, decision);

                    if (decision.IsRefusal)
                    {
                        // A refusal carries no result of its own, so the value comes from a registered mapper. Without
                        // one it reaches the caller as an exception, which is excluded from the recoverable filter so
                        // error handlers do not see a decision as a fault.
                        try
                        {
                            messageResult = messageDependencies
                                .ResolveRefusalResult<TMessageResult>(message, decision);
                        }
                        catch (Exception refusal) when (refusal is LiteBusMessageDeniedException
                                                            or LiteBusMessageInvalidException)
                        {
                            failure = refusal;
                            throw;
                        }

                        return messageResult;
                    }

                    messageResult = decision.ResolveResult<TMessageResult>(message.GetType());
                    return messageResult;
                }

                var handler = SingleMainHandlerResolver.Resolve(messageDependencies, message.GetType());

                messageResult = await HandlerInvocation.InvokeMainHandlerAsync<TMessage, TMessageResult>(
                    handler,
                    message,
                    executionContext.CancellationToken).ConfigureAwait(false);

                await messageDependencies.RunAsyncPostHandlers(
                    message,
                    messageResult,
                    executionContext.CancellationToken).ConfigureAwait(false);
            }

            // A post-handler may have written an override result to the execution context.
            // When present, it takes precedence over the value returned by the main handler.
            if (executionContext.MessageResult is not null)
            {
                return (TMessageResult) executionContext.MessageResult;
            }
        }
        catch (OperationCanceledException canceledException)
        {
            outcome = MediationOutcome.Canceled;
            failure = canceledException;
            throw;
        }
        catch (MessageFaultException fault)
        {
            // A configuration or dependency failure is recorded with its fault code and propagates. It is never a
            // refusal, so it is offered to neither the classifiers nor the translators, and the error handlers do
            // not see a fault no message recovery can fix.
            outcome = MediationOutcome.Failed;
            reason = fault.Reason ?? fault.Message;
            code = fault.Code;
            failure = fault;
            throw;
        }
        catch (Exception e) when (MediationExceptionFilters.IsRecoverableMediationException(e))
        {
            var refusalMatched = MediationExceptionFilters.TryClassifyRefusal(
                messageDependencies.FaultRefusalClassifiers,
                e,
                out var refusal);

            if (!refusalMatched)
            {
                // Translators run after the classifiers, so a fault the synchronous seam already recognizes keeps
                // the refusal it always had. With no translator registered this is a pass over an empty list.
                var translated = await RefusalExceptionTranslation.TryTranslateAsync(
                    messageDependencies.RefusalExceptionTranslators,
                    e,
                    executionContext.CancellationToken).ConfigureAwait(false);

                if (translated.HasValue)
                {
                    refusal = translated.Value;
                    refusalMatched = true;
                }
            }

            if (refusalMatched)
            {
                outcome = refusal.Outcome;
                reason = refusal.Reason;
                code = refusal.Code;

                // Only a Try call installs a capture, so this is a dictionary miss on every ordinary mediation.
                MediationEndingCapture.Record(executionContext, refusal);

                // A recognized fault is a refusal rather than a fault, so the error handlers never see it and the
                // completion stage observes the refusal outcome. Without a mapper it reaches the caller as the
                // refusal exception, which is excluded from the recoverable filter so it is not offered again.
                try
                {
                    messageResult = messageDependencies
                        .ResolveRefusalResult<TMessageResult>(message, refusal, e);
                }
                catch (Exception refusalException) when (refusalException is LiteBusMessageDeniedException
                                                             or LiteBusMessageInvalidException)
                {
                    failure = refusalException;
                    throw;
                }

                return messageResult;
            }

            outcome = MediationOutcome.Failed;
            failure = e;

            var errorContext = await messageDependencies
                .RunAsyncErrorHandlers(message, messageResult, e, executionContext)
                .ConfigureAwait(false);

            // Reaching here means an error handler recovered: the stage rethrows otherwise. The outcome stays Failed
            // so the audit trail still records that a fault occurred, but no exception is recorded, which is what
            // distinguishes a recovered fault from one that propagated and what lets a completion-handler fault
            // propagate instead of being suppressed into an exception nobody receives.
            failure = null;

            if (errorContext.HandledResult is TMessageResult handledResult)
            {
                // The recovered value is what the caller receives, so the completion stage has to see it too. Returning
                // it without recording it would hand an audit trail the default the main handler never produced.
                messageResult = handledResult;

                return handledResult;
            }

            // A handler that claims the fault without a usable result recovers the message, and the caller receives the
            // default value. A global error handler cannot know a message's result type, so this is how it absorbs a
            // fault; a handler that has a fallback value supplies it through HandledResult.
        }
#pragma warning disable CA1031 // A non-recoverable fault must still be recorded before completion handlers run.
        catch (Exception e)
#pragma warning restore CA1031
        {
            // Resolution failures, idempotency misconfiguration, and escaped refusals bypass the error stage, but
            // completion must not observe Succeeded for a mediation that threw. An ending already recorded, such as
            // a refusal the pre stages decided, keeps what it recorded. An escaped refusal from a delegated mediation
            // or from the handler itself records Denied or Invalid so telemetry and completion classify it accurately.
            if (failure is null)
            {
                if (e is LiteBusMessageDeniedException denied)
                {
                    outcome = MediationOutcome.Denied;
                    reason = denied.Reason ?? denied.Message;
                    code = denied.Code;
                    failure = denied;
                }
                else if (e is LiteBusMessageInvalidException invalid)
                {
                    outcome = MediationOutcome.Invalid;
                    reason = invalid.Failures.Count > 0
                        ? string.Join("; ", invalid.Failures.Select(static f => f.ToString()))
                        : invalid.Message;
                    code = invalid.Failures.Count == 1 ? invalid.Failures[0].Code : null;
                    failure = invalid;
                }
                else
                {
                    outcome = MediationOutcome.Failed;
                    failure = e;
                }
            }

            throw;
        }
        finally
        {
            var elapsed = Stopwatch.GetElapsedTime(startedAt);
            MediationTelemetry.RecordMediation(activity, message.GetType(), outcome, code, elapsed);

            await messageDependencies
                .RunAsyncCompletionHandlers(
                    message,
                    executionContext,
                    outcome,
                    failure,
                    reason,
                    code,
                    messageResult,
                    elapsed)
                .ConfigureAwait(false);
        }

        return messageResult!;
    }
}
