using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Outbox.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Testing;

/// <summary>
///     Delivers one captured snapshot of outbox envelopes through the registered targeted lease store,
///     dispatcher, and state writer.
/// </summary>
/// <remarks>
///     Targeted leasing claims listed pending or failed envelopes regardless of their visibility timestamp,
///     which is what lets test helpers force delivery of fallback-delayed rows. Callers capture the snapshot
///     and apply their own visibility bound before calling, so this type never decides what is due.
/// </remarks>
internal static class TargetedOutboxDelivery
{
    /// <summary>
    ///     The delegate that writes a test-delivery dispatch failure event.
    /// </summary>
    private static readonly Action<ILogger, Guid, int, Exception> DispatchFailedMessage =
        LoggerMessage.Define<Guid, int>(
            LogLevel.Warning,
            new EventId(3101, "DispatchFailed"),
            "Outbox test delivery dispatch failed for envelope {EnvelopeId} at attempt {AttemptCount}.");

    /// <summary>
    ///     The delegate that writes a tolerated after-dispatch hook failure event.
    /// </summary>
    private static readonly Action<ILogger, Guid, Exception> AfterDispatchCompletedMessage =
        LoggerMessage.Define<Guid>(
            LogLevel.Warning,
            new EventId(3102, "AfterDispatchCompleted"),
            "An after-dispatch hook failed for envelope {EnvelopeId}; completing the dispatch despite the hook failure.");

    /// <summary>
    ///     The delegate that writes a dead-lettering after-dispatch hook failure event.
    /// </summary>
    private static readonly Action<ILogger, Guid, Exception> AfterDispatchDeadLetteredMessage =
        LoggerMessage.Define<Guid>(
            LogLevel.Warning,
            new EventId(3103, "AfterDispatchDeadLettered"),
            "An after-dispatch hook failed for envelope {EnvelopeId}; moving the envelope to dead letter.");

    /// <summary>
    ///     The delegate that writes the event for a permanent-failure classifier that threw.
    /// </summary>
    private static readonly Action<ILogger, Guid, Exception> PermanentFailureClassifierFailedMessage =
        LoggerMessage.Define<Guid>(
            LogLevel.Warning,
            new EventId(3104, "PermanentFailureClassifierFailed"),
            "The permanent-failure classifier threw for envelope {EnvelopeId}; the failure follows the retry schedule.");

    /// <summary>
    ///     Waits for tracked background immediate dispatches when the host registered an
    ///     <see cref="IOutboxImmediateDispatchMonitor" />; hosts without one resolve to an immediate no-op.
    /// </summary>
    /// <param name="provider">The service provider built for the test host.</param>
    /// <param name="cancellationToken">A token that cancels waiting without cancelling the running dispatches.</param>
    /// <returns>A task that completes when no tracked immediate dispatch is in flight.</returns>
    public static async Task WaitForInFlightAsync(IServiceProvider provider, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var monitor = provider.GetService<IOutboxImmediateDispatchMonitor>();

        if (monitor is not null)
        {
            await monitor.WaitForInFlightAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Leases the supplied envelope identifiers by targeted lease and dispatches each claimed envelope once,
    ///     in the order the identifiers were supplied.
    /// </summary>
    /// <param name="provider">The service provider built for the test host.</param>
    /// <param name="messageIds">The captured envelope identifiers to deliver.</param>
    /// <param name="cancellationToken">A token that cancels delivery; undispatched leases are released.</param>
    /// <returns>The pass result counting leased, published, failed, and dead-lettered envelopes.</returns>
    /// <remarks>
    ///     A dispatch failure follows the registered processor <c>Retry</c> policy when the host
    ///     registered processor options: the envelope is dead-lettered at the attempt bound, when the failure is not
    ///     retryable (a refusal or a missing handler, including a wrapped one), or when the retry policy marks the
    ///     failure permanent, and otherwise failed with the calculated retry delay as its next visibility. Caller
    ///     cancellation, including a wrapped cancellation, releases every remaining lease without consuming an
    ///     attempt. Registered <see cref="IProcessorEnvelopeHook" /> implementations run around each dispatch in
    ///     registration order, matching the outbox processor. A retry-delay or persistence failure releases the
    ///     current and remaining leases and then throws, so no leased envelope is stranded. Envelopes the targeted
    ///     lease cannot claim are skipped and counted in neither outcome.
    /// </remarks>
    public static async Task<ProcessorPassResult> DeliverAsync(
        IServiceProvider provider,
        IReadOnlyList<Guid> messageIds,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(messageIds);

        var stopwatch = Stopwatch.StartNew();

        if (messageIds.Count == 0)
        {
            return new ProcessorPassResult { LeasedCount = 0, ElapsedTime = stopwatch.Elapsed };
        }

        var leaseStore = provider.GetService<IOutboxTargetedLeaseStore>()
            ?? throw new InvalidOperationException(
                "Outbox test delivery requires IOutboxTargetedLeaseStore in the service provider. "
                + "Register an outbox store that implements targeted leasing (the in-memory, EF Core, PostgreSQL, "
                + "and SQLite stores do), or call the processor helpers instead.");
        var dispatcher = provider.GetService<IOutboxDispatcher>()
            ?? throw new InvalidOperationException(
                "Outbox test delivery requires IOutboxDispatcher in the service provider. "
                + "Register an outbox dispatcher (in-process or transport) before delivering staged envelopes.");
        var stateWriter = provider.GetService<IOutboxStateWriter>()
            ?? throw new InvalidOperationException(
                "Outbox test delivery requires IOutboxStateWriter in the service provider. "
                + "Register the outbox store role that persists terminal envelope transitions.");

        var clock = provider.GetService<TimeProvider>() ?? TimeProvider.System;
        var options = provider.GetService<OutboxProcessorOptions>();
        var retry = options?.Retry ?? new RetryOptions();
        var leaseDuration = options is not null && options.LeaseDuration > TimeSpan.Zero
            ? options.LeaseDuration
            : TimeSpan.FromMinutes(1);
        var leaseBaseOwner = string.IsNullOrWhiteSpace(options?.LeaseOwner)
            ? "litebus-test-harness"
            : options.LeaseOwner;
        var leaseOwner = $"{leaseBaseOwner}:{Guid.NewGuid():N}";
        var hooks = ResolveHooks(provider);
        var logger = provider.GetService<ILoggerFactory>()?.CreateLogger(typeof(TargetedOutboxDelivery).FullName!)
            ?? NullLogger.Instance;

        var leased = await leaseStore.LeaseByIdAsync(
            new OutboxTargetedLeaseRequest
            {
                MessageIds = messageIds,
                LeaseOwner = leaseOwner,
                Now = clock.GetUtcNow(),
                LeaseDuration = leaseDuration
            },
            cancellationToken).ConfigureAwait(false);

        var leasedById = new Dictionary<Guid, OutboxEnvelope>(leased.Count);

        foreach (var envelope in leased)
        {
            leasedById[envelope.Id] = envelope;
        }

        List<OutboxEnvelope> ordered = [];

        foreach (var messageId in messageIds)
        {
            if (leasedById.TryGetValue(messageId, out var claimed))
            {
                ordered.Add(claimed);
            }
        }

        var succeededCount = 0;
        var failedCount = 0;
        var deadLetteredCount = 0;

        for (var index = 0; index < ordered.Count; index++)
        {
            var envelope = ordered[index];
            var hookEnvelope = new HookEnvelopeAdapter(envelope);
            var dispatchCompleted = false;
            var afterDispatchCompleted = false;
            var leasesReleased = false;
            OutboxEnvelope? updated = null;

#pragma warning disable CA1031 // Test delivery maps dispatcher, hook, and persistence failures through the processor rules below and releases every remaining lease before any failure escapes.
            try
            {
                try
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    await RunBeforeDispatchAsync(hooks, hookEnvelope, cancellationToken).ConfigureAwait(false);
                    RunPrepareDispatchScope(hooks, hookEnvelope);

                    if (!ShouldDispatch(hooks, hookEnvelope))
                    {
                        updated = envelope.AsPublished(clock.GetUtcNow());
                        dispatchCompleted = true;
                    }
                    else
                    {
                        await dispatcher.DispatchAsync(envelope, OutboxDispatchKind.Background, cancellationToken).ConfigureAwait(false);
                        updated = envelope.AsPublished(clock.GetUtcNow());
                        dispatchCompleted = true;
                    }
                }
                catch (Exception exception) when (MediationExceptionFilters.IsCallerCancellation(exception, cancellationToken))
                {
                    await ReleaseRemainingAsync(ordered, index, leaseStore, clock).ConfigureAwait(false);
                    leasesReleased = true;
                    throw;
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    var failure = MessageFailure.From(exception, clock.GetUtcNow());

                    DispatchFailedMessage(logger, envelope.Id, envelope.AttemptCount, exception);

                    // A refusal or a missing handler produces the same outcome on every attempt, so spending the
                    // retry schedule on it only delays the dead-letter entry a test is waiting to see.
                    if (envelope.AttemptCount >= retry.MaxAttempts
                        || !MediationExceptionFilters.IsRetryableDispatchException(exception)
                        || IsPermanentFailure(retry, exception, envelope.Id, logger))
                    {
                        updated = envelope.AsDeadLettered(failure);
                    }
                    else
                    {
                        var visibleAfter = clock.GetUtcNow().Add(retry.CalculateDelay(envelope.AttemptCount));
                        updated = envelope.AsFailed(failure, visibleAfter);
                    }
                }

                if (updated?.Status == OutboxStatus.Published)
                {
                    var persistToken = options?.HonorShutdownTokenOnPersist == true
                        ? cancellationToken
                        : CancellationToken.None;

                    try
                    {
                        await RunAfterDispatchAsync(hooks, hookEnvelope, persistToken).ConfigureAwait(false);
                        afterDispatchCompleted = true;
                    }
                    catch (Exception exception) when (exception is not OperationCanceledException)
                    {
                        if (options?.HookFailurePolicy == ProcessorHookFailurePolicy.CompleteDespiteHookFailure)
                        {
                            AfterDispatchCompletedMessage(logger, updated!.Id, exception);
                        }
                        else
                        {
                            AfterDispatchDeadLetteredMessage(logger, updated!.Id, exception);
                            updated = envelope.AsDeadLettered(MessageFailure.From(exception, clock.GetUtcNow()));
                        }
                    }
                }

                var persistResult = await stateWriter.PersistAsync([updated!], cancellationToken).ConfigureAwait(false);

                if (persistResult.SkippedCount > 0)
                {
                    continue;
                }

                switch (updated!.Status)
                {
                    case OutboxStatus.Published:
                        succeededCount++;
                        break;
                    case OutboxStatus.Failed:
                        failedCount++;
                        break;
                    case OutboxStatus.DeadLettered:
                        deadLetteredCount++;
                        break;
                }
            }
            catch (Exception)
            {
                if (!leasesReleased)
                {
                    await ReleaseRemainingAsync(ordered, index, leaseStore, clock).ConfigureAwait(false);
                }

                throw;
            }
            finally
            {
                if (!dispatchCompleted
                    || (updated?.Status == OutboxStatus.Published && !afterDispatchCompleted))
                {
                    RunAbandonDispatchScopes(hooks, hookEnvelope);
                }
            }
#pragma warning restore CA1031
        }

        stopwatch.Stop();

        return new ProcessorPassResult
        {
            LeasedCount = ordered.Count,
            SucceededCount = succeededCount,
            FailedCount = failedCount,
            DeadLetteredCount = deadLetteredCount,
            ElapsedTime = stopwatch.Elapsed
        };
    }

    /// <summary>
    ///     Releases every leased envelope from the supplied index onward back to the store without counting the
    ///     attempt the lease consumed.
    /// </summary>
    /// <param name="ordered">The leased envelopes in delivery order.</param>
    /// <param name="startIndex">The index of the first envelope that was not dispatched.</param>
    /// <param name="leaseStore">The targeted lease store that releases each envelope under its lease fence.</param>
    /// <param name="clock">The clock used for the release visibility timestamp.</param>
    /// <returns>A task representing the asynchronous release.</returns>
    private static async Task ReleaseRemainingAsync(
        List<OutboxEnvelope> ordered,
        int startIndex,
        IOutboxTargetedLeaseStore leaseStore,
        TimeProvider clock)
    {
        var visibleAfter = clock.GetUtcNow();

        for (var index = startIndex; index < ordered.Count; index++)
        {
            var envelope = ordered[index];

            if (envelope.LeaseOwner is not null)
            {
                await leaseStore.ReleaseByIdAsync(
                    new OutboxTargetedReleaseRequest(envelope.Id, envelope.LeaseOwner, envelope.LeaseGeneration, visibleAfter),
                    CancellationToken.None).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    ///     Determines whether the application-supplied permanent-failure classifier recognizes one dispatch failure.
    /// </summary>
    /// <param name="retry">The retry settings carrying the classifier, or <see langword="null" /> for none.</param>
    /// <param name="exception">The exception that ended the dispatch.</param>
    /// <param name="messageId">The identifier of the envelope whose failure is classified.</param>
    /// <param name="logger">Records a classifier that throws.</param>
    /// <returns><see langword="true" /> when the classifier recognizes the failure as permanent.</returns>
    private static bool IsPermanentFailure(RetryOptions retry, Exception exception, Guid messageId, ILogger logger)
    {
        var classifier = retry.IsPermanentFailure;

        if (classifier is null)
        {
            return false;
        }

#pragma warning disable CA1031 // A throwing classifier is treated as non-permanent so a faulty predicate cannot lose a message.
        try
        {
            return classifier(exception);
        }
        catch (Exception classifierException)
        {
            PermanentFailureClassifierFailedMessage(logger, messageId, classifierException);
            return false;
        }
#pragma warning restore CA1031
    }

    /// <summary>
    ///     Resolves registered processor envelope hooks from the service provider in registration order.
    /// </summary>
    /// <param name="provider">The service provider built for the test host.</param>
    /// <returns>The registered hooks, or an empty array when none are registered.</returns>
    private static IProcessorEnvelopeHook[] ResolveHooks(IServiceProvider provider)
    {
        if (provider.GetService(typeof(IEnumerable<IProcessorEnvelopeHook>)) is IEnumerable<IProcessorEnvelopeHook> hooks)
        {
            return [.. hooks];
        }

        if (provider.GetService(typeof(IProcessorEnvelopeHook)) is IProcessorEnvelopeHook hook)
        {
            return [hook];
        }

        return [];
    }

    /// <summary>
    ///     Runs every hook before dispatch begins.
    /// </summary>
    /// <param name="hooks">The registered processor envelope hooks.</param>
    /// <param name="envelope">The leased envelope being dispatched, projected for hooks.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes before dispatch begins.</returns>
    private static async Task RunBeforeDispatchAsync(
        IProcessorEnvelopeHook[] hooks,
        HookEnvelopeAdapter envelope,
        CancellationToken cancellationToken)
    {
        foreach (var hook in hooks)
        {
            await hook.BeforeDispatchAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Re-establishes hook-owned dispatch scope before the dispatcher runs.
    /// </summary>
    /// <param name="hooks">The registered processor envelope hooks.</param>
    /// <param name="envelope">The leased envelope being dispatched, projected for hooks.</param>
    private static void RunPrepareDispatchScope(IProcessorEnvelopeHook[] hooks, HookEnvelopeAdapter envelope)
    {
        foreach (var hook in hooks)
        {
            hook.PrepareDispatchScope(envelope);
        }
    }

    /// <summary>
    ///     Determines whether every hook permits the dispatcher to run.
    /// </summary>
    /// <param name="hooks">The registered processor envelope hooks.</param>
    /// <param name="envelope">The leased envelope being dispatched, projected for hooks.</param>
    /// <returns><see langword="true" /> when every hook permits dispatch; otherwise, <see langword="false" />.</returns>
    /// <remarks>
    ///     Every hook is asked even once one has declined, because a hook may be establishing state it expects to
    ///     release when the dispatch scope is abandoned.
    /// </remarks>
    private static bool ShouldDispatch(IProcessorEnvelopeHook[] hooks, HookEnvelopeAdapter envelope)
    {
        var shouldDispatch = true;

        foreach (var hook in hooks)
        {
            shouldDispatch &= hook.ShouldDispatch(envelope);
        }

        return shouldDispatch;
    }

    /// <summary>
    ///     Runs every hook after dispatch completes successfully and before terminal state is persisted.
    /// </summary>
    /// <param name="hooks">The registered processor envelope hooks.</param>
    /// <param name="envelope">The leased envelope being dispatched, projected for hooks.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes after hook post-processing finishes.</returns>
    private static async Task RunAfterDispatchAsync(
        IProcessorEnvelopeHook[] hooks,
        HookEnvelopeAdapter envelope,
        CancellationToken cancellationToken)
    {
        foreach (var hook in hooks)
        {
            await hook.AfterDispatchAsync(envelope, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Releases hook-owned dispatch state after dispatch or after-dispatch processing stops on a failure.
    /// </summary>
    /// <param name="hooks">The registered processor envelope hooks.</param>
    /// <param name="envelope">The leased envelope being dispatched, projected for hooks.</param>
    /// <remarks>
    ///     Every hook runs even when an earlier hook throws, so one failing hook cannot leak another hook's scope.
    ///     After all hooks run, the first failure is rethrown with its original stack trace when exactly one hook
    ///     failed, or wrapped in an <see cref="AggregateException" /> when several failed. The catch stays broad
    ///     because hooks are application-owned implementations whose failure types cannot be enumerated here.
    /// </remarks>
    private static void RunAbandonDispatchScopes(IProcessorEnvelopeHook[] hooks, HookEnvelopeAdapter envelope)
    {
        List<Exception>? failures = null;

        foreach (var hook in hooks)
        {
#pragma warning disable CA1031 // Hooks are application-owned; every failure type must still release later hooks.
            try
            {
                hook.AbandonDispatchScope(envelope);
            }
            catch (Exception exception)
            {
                failures ??= [];
                failures.Add(exception);
            }
#pragma warning restore CA1031
        }

        if (failures is null)
        {
            return;
        }

        if (failures.Count > 1)
        {
            throw new AggregateException(failures);
        }

        ExceptionDispatchInfo.Capture(failures[0]).Throw();
    }

    /// <summary>
    ///     Projects one leased outbox envelope to the axis-neutral hook envelope contract.
    /// </summary>
    private sealed class HookEnvelopeAdapter : IProcessorEnvelope
    {
        /// <summary>
        ///     The outbox envelope being projected.
        /// </summary>
        private readonly OutboxEnvelope _envelope;

        /// <summary>
        ///     Initializes a new instance of the <see cref="HookEnvelopeAdapter" /> class.
        /// </summary>
        /// <param name="envelope">The outbox envelope to project.</param>
        public HookEnvelopeAdapter(OutboxEnvelope envelope)
        {
            ArgumentNullException.ThrowIfNull(envelope);

            _envelope = envelope;
        }

        /// <inheritdoc />
        public Guid MessageId => _envelope.Id;

        /// <inheritdoc />
        public string ContractName => _envelope.ContractName;

        /// <inheritdoc />
        public int ContractVersion => _envelope.ContractVersion;

        /// <inheritdoc />
        public string? CorrelationId => _envelope.CorrelationId;

        /// <inheritdoc />
        public string? CausationId => _envelope.CausationId;

        /// <inheritdoc />
        public string? TenantId => _envelope.TenantId;

        /// <inheritdoc />
        public string? Payload => _envelope.Payload;
    }
}
