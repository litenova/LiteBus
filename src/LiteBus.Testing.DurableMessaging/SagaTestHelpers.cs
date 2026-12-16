using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Saga.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Testing;

/// <summary>
///     Deterministic saga wakeup helpers for full-host integration tests with background processors disabled.
/// </summary>
/// <remarks>
///     Scheduled saga wakeups are ordinary outbox envelopes carrying the
///     <see cref="SagaOrchestratorWakeup.ContractName" /> contract with a future visibility timestamp. Running the
///     due wakeups therefore leases only those envelopes by identifier and dispatches them through the registered
///     dispatcher, which routes each wakeup to the orchestrator runner that owns its saga definition. Resuming one
///     saga enqueues a fresh wakeup for its correlation and delivers that envelope the same way.
/// </remarks>
public static class SagaTestHelpers
{
    /// <summary>
    ///     The maximum number of capture-and-deliver passes one due-wakeup run performs before it fails.
    /// </summary>
    private const int MaxWakeupPasses = 64;

    /// <summary>
    ///     Delivers every saga orchestrator wakeup envelope that is due at the provider clock time.
    /// </summary>
    /// <param name="provider">The service provider built for the test host.</param>
    /// <param name="cancellationToken">A token that cancels delivery.</param>
    /// <returns>The pass result counting leased, published, failed, and dead-lettered wakeup envelopes.</returns>
    /// <remarks>
    ///     Only wakeup envelopes in the pending or failed state whose visibility timestamp has been reached are
    ///     captured; future wakeups and unrelated envelopes stay pending. Each pass first waits for tracked
    ///     background immediate dispatches when the host registered an
    ///     <see cref="IOutboxImmediateDispatchMonitor" />, then captures and delivers the due wakeups. The capture
    ///     repeats after every pass, so a wakeup staged during a resumed pass that is already due at the provider
    ///     clock is also delivered before the call returns. The call fails when wakeups are still due after the
    ///     pass budget runs out.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    ///     Wakeup envelopes were still due after the maximum number of capture-and-deliver passes.
    /// </exception>
    public static async Task<ProcessorPassResult> RunDueSagaWakeupsAsync(
        IServiceProvider provider,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);

        var stopwatch = Stopwatch.StartNew();
        var harness = new OutboxTestHarness(provider);
        var clock = provider.GetService<TimeProvider>() ?? TimeProvider.System;
        var leasedCount = 0;
        var succeededCount = 0;
        var failedCount = 0;
        var deadLetteredCount = 0;

        for (var passIndex = 0; passIndex < MaxWakeupPasses; passIndex++)
        {
            await TargetedOutboxDelivery.WaitForInFlightAsync(provider, cancellationToken).ConfigureAwait(false);

            var envelopes = await harness.ReadEnvelopesAsync(
                new OutboxMessageFilter
                {
                    ContractName = SagaOrchestratorWakeup.ContractName,
                    Statuses = [OutboxStatus.Pending, OutboxStatus.Failed]
                },
                cancellationToken).ConfigureAwait(false);

            var now = clock.GetUtcNow();
            List<Guid> dueMessageIds = [];

            foreach (var envelope in envelopes)
            {
                if (envelope.VisibleAfter is null || envelope.VisibleAfter <= now)
                {
                    dueMessageIds.Add(envelope.Id);
                }
            }

            if (dueMessageIds.Count == 0)
            {
                stopwatch.Stop();

                return new ProcessorPassResult
                {
                    LeasedCount = leasedCount,
                    SucceededCount = succeededCount,
                    FailedCount = failedCount,
                    DeadLetteredCount = deadLetteredCount,
                    ElapsedTime = stopwatch.Elapsed
                };
            }

            var pass = await TargetedOutboxDelivery.DeliverAsync(provider, dueMessageIds, cancellationToken)
                .ConfigureAwait(false);
            leasedCount += pass.LeasedCount;
            succeededCount += pass.SucceededCount;
            failedCount += pass.FailedCount;
            deadLetteredCount += pass.DeadLetteredCount;
        }

        throw new InvalidOperationException(
            $"Saga wakeup delivery ran {MaxWakeupPasses} passes and wakeup envelopes are still due at the provider clock. "
            + "Check the saga scheduler and retry configuration for wakeups that never settle.");
    }

    /// <summary>
    ///     Enqueues and delivers one saga orchestrator wakeup so the owning runner resumes the saga pass.
    /// </summary>
    /// <param name="provider">The service provider built for the test host.</param>
    /// <param name="sagaDefinitionId">The saga definition identifier that owns the orchestration.</param>
    /// <param name="correlationKey">The business key that identifies the saga instance to resume.</param>
    /// <param name="tenantId">
    ///     The tenant stored on the wakeup envelope; <see langword="null" /> or blank stores an unscoped wakeup.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the enqueue or the delivery.</param>
    /// <returns>A task that completes when the wakeup has been delivered or was already published by immediate dispatch.</returns>
    /// <remarks>
    ///     When background immediate dispatch already published the wakeup while the call waited for in-flight
    ///     dispatches, no second delivery happens. When the targeted lease cannot claim the wakeup envelope, or
    ///     the delivery fails or dead-letters it, the call throws instead of reporting a resume that did not happen.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    ///     The wakeup envelope was dead-lettered instead of delivered, or it could not be claimed and delivered.
    /// </exception>
    public static async Task ResumeSagaAsync(
        IServiceProvider provider,
        string sagaDefinitionId,
        string correlationKey,
        string? tenantId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentException.ThrowIfNullOrWhiteSpace(sagaDefinitionId);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationKey);

        var outbox = provider.GetRequiredService<IOutbox>();
        var wakeup = new SagaOrchestratorWakeup(sagaDefinitionId, correlationKey);
        var metadata = string.IsNullOrWhiteSpace(tenantId)
            ? OutboxEnqueueMetadata.Immediate
            : OutboxEnqueueMetadata.Immediate with { Tenant = new TenantScope.Isolated(tenantId) };

        var receipt = await outbox
            .EnqueueAsync(OutboxEnqueueItem<SagaOrchestratorWakeup>.From(wakeup, metadata), cancellationToken)
            .ConfigureAwait(false);

        await TargetedOutboxDelivery.WaitForInFlightAsync(provider, cancellationToken).ConfigureAwait(false);

        var harness = new OutboxTestHarness(provider);
        var envelopes = await harness.ReadEnvelopesAsync(
            new OutboxMessageFilter { MessageId = receipt.Id },
            cancellationToken).ConfigureAwait(false);

        if (envelopes.Count == 0)
        {
            throw new InvalidOperationException(
                $"Saga wakeup envelope '{receipt.Id}' was accepted by the outbox writer but no stored row matches it. "
                + "Check that the provider and the writer share one outbox store.");
        }

        switch (envelopes[0].Status)
        {
            case OutboxStatus.Published:
                return;
            case OutboxStatus.Pending:
            case OutboxStatus.Failed:
            case OutboxStatus.Publishing:
                var pass = await TargetedOutboxDelivery.DeliverAsync(provider, [receipt.Id], cancellationToken)
                    .ConfigureAwait(false);

                if (pass.SucceededCount > 0)
                {
                    return;
                }

                if (pass.DeadLetteredCount > 0)
                {
                    var deadLettered = await harness.ReadEnvelopesAsync(
                        new OutboxMessageFilter { MessageId = receipt.Id },
                        cancellationToken).ConfigureAwait(false);
                    var lastError = deadLettered.Count > 0 ? deadLettered[0].LastError : null;

                    throw new InvalidOperationException(
                        $"Saga wakeup envelope '{receipt.Id}' for saga definition '{sagaDefinitionId}' and correlation "
                        + $"'{correlationKey}' was dead-lettered instead of delivered. "
                        + $"Last error: {lastError ?? "(none)"}");
                }

                throw new InvalidOperationException(
                    $"Saga wakeup envelope '{receipt.Id}' for saga definition '{sagaDefinitionId}' and correlation "
                    + $"'{correlationKey}' could not be claimed and delivered (leased {pass.LeasedCount}, "
                    + $"failed {pass.FailedCount}). A lease may still be active on the envelope, or the dispatch "
                    + "failed and the envelope is waiting for its retry visibility.");
            case OutboxStatus.DeadLettered:
                throw new InvalidOperationException(
                    $"Saga wakeup envelope '{receipt.Id}' for saga definition '{sagaDefinitionId}' and correlation "
                    + $"'{correlationKey}' was dead-lettered instead of delivered. "
                    + $"Last error: {envelopes[0].LastError ?? "(none)"}");
            default:
                throw new InvalidOperationException(
                    $"Saga wakeup envelope '{receipt.Id}' has the unrecognized status '{envelopes[0].Status}' "
                    + "and cannot be resumed.");
        }
    }
}
