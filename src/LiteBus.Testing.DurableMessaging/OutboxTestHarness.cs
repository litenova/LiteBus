using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Testing;

/// <summary>
///     Typed inspection and deterministic delivery over the outbox of one composed test host.
/// </summary>
/// <remarks>
///     <para>
///         Reads go through <see cref="IOutboxManager" /> when the host registered it and through
///         <see cref="IOutboxMessageQuery" /> otherwise, and payloads are deserialized with the registered
///         <see cref="IMessageSerializer" /> so single-hop use-case tests assert the exact staged event without raw
///         store queries.
///     </para>
///     <para>
///         Delivery captures the envelope identifiers that exist when a call starts and processes only those rows,
///         so follow-on envelopes staged by reactions during delivery stay pending for the next call. With
///         <c>ignoreVisibilityDelay</c> set, the capture ignores <see cref="OutboxEnvelope.VisibleAfter" /> (bounded
///         by <c>maxVisibilityAhead</c> when supplied), which flushes envelopes persisted with an immediate-dispatch
///         fallback delay without polling sleeps. Delivery waits for tracked background immediate dispatches through
///         <see cref="IOutboxImmediateDispatchMonitor" /> when the host registered one.
///     </para>
/// </remarks>
public sealed class OutboxTestHarness
{
    /// <summary>
    ///     The page size used when paging stored envelopes for a read or a delivery capture.
    /// </summary>
    private const int QueryPageSize = 200;

    /// <summary>
    ///     The maximum number of processor passes the processor fallback runs for one captured snapshot.
    /// </summary>
    private const int MaxFallbackPasses = 100;

    /// <summary>
    ///     Gets the service provider the harness resolves outbox roles from on every call.
    /// </summary>
    private readonly IServiceProvider _services;

    /// <summary>
    ///     Initializes a new instance of the <see cref="OutboxTestHarness" /> class.
    /// </summary>
    /// <param name="services">The service provider built for the test host.</param>
    public OutboxTestHarness(IServiceProvider services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>
    ///     Creates a harness over the supplied service provider.
    /// </summary>
    /// <param name="services">The service provider built for the test host.</param>
    /// <returns>A harness bound to the provider.</returns>
    public static OutboxTestHarness Create(IServiceProvider services)
    {
        return new OutboxTestHarness(services);
    }

    /// <summary>
    ///     Reads the staged envelopes of one event type with their payloads deserialized as
    ///     <typeparamref name="TEvent" />.
    /// </summary>
    /// <typeparam name="TEvent">The concrete event type to read.</typeparam>
    /// <param name="status">
    ///     The envelope status to match, or <see langword="null" /> to read every status. Defaults to
    ///     <see cref="OutboxStatus.Pending" />.
    /// </param>
    /// <param name="tenantId">
    ///     The tenant to match, passed to the store filter unchanged; <see langword="null" /> reads every tenant and
    ///     an empty or blank value matches only unscoped rows.
    /// </param>
    /// <param name="handler">
    ///     The per-handler delivery name to match against <see cref="OutboxEnvelope.Handler" />, or
    ///     <see langword="null" /> to read broadcast and targeted envelopes alike.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the read.</param>
    /// <returns>The matching typed envelopes in store query order.</returns>
    /// <remarks>
    ///     Envelopes are selected by the contract name registered for <typeparamref name="TEvent" /> when a contract
    ///     reader is registered. Without one, every envelope in the status and tenant slice is deserialized as
    ///     <typeparamref name="TEvent" /> and envelopes whose payload does not deserialize are skipped.
    /// </remarks>
    public Task<IReadOnlyList<OutboxTestEnvelope<TEvent>>> ReadStagedAsync<TEvent>(
        OutboxStatus? status = OutboxStatus.Pending,
        string? tenantId = null,
        string? handler = null,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        IReadOnlyList<OutboxStatus>? statuses = status is null ? null : [status.Value];
        return ReadTypedAsync<TEvent>(statuses, tenantId, handler, cancellationToken);
    }

    /// <summary>
    ///     Reads the dead-lettered envelopes of one event type with their payloads deserialized as
    ///     <typeparamref name="TEvent" />.
    /// </summary>
    /// <typeparam name="TEvent">The concrete event type to read.</typeparam>
    /// <param name="tenantId">
    ///     The tenant to match, passed to the store filter unchanged; <see langword="null" /> reads every tenant and
    ///     an empty or blank value matches only unscoped rows.
    /// </param>
    /// <param name="handler">
    ///     The per-handler delivery name to match against <see cref="OutboxEnvelope.Handler" />, or
    ///     <see langword="null" /> to read broadcast and targeted envelopes alike.
    /// </param>
    /// <param name="cancellationToken">A token that cancels the read.</param>
    /// <returns>
    ///     The dead-lettered typed envelopes; each row reports <see cref="OutboxEnvelope.AttemptCount" />,
    ///     <see cref="OutboxEnvelope.LastError" />, and <see cref="OutboxEnvelope.ContractName" /> for exact
    ///     failure assertions.
    /// </returns>
    public Task<IReadOnlyList<OutboxTestEnvelope<TEvent>>> ReadDeadLettersAsync<TEvent>(
        string? tenantId = null,
        string? handler = null,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        return ReadTypedAsync<TEvent>([OutboxStatus.DeadLettered], tenantId, handler, cancellationToken);
    }

    /// <summary>
    ///     Reads stored outbox envelopes matching the supplied filter, paging until the store reports no more rows.
    /// </summary>
    /// <param name="filter">The optional predicates applied to stored rows; an unrestricted filter when omitted.</param>
    /// <param name="cancellationToken">A token that cancels the read.</param>
    /// <returns>Every matching envelope in store query order.</returns>
    public Task<IReadOnlyList<OutboxEnvelope>> ReadEnvelopesAsync(
        OutboxMessageFilter? filter = null,
        CancellationToken cancellationToken = default)
    {
        return QueryAllAsync(filter ?? new OutboxMessageFilter(), cancellationToken);
    }

    /// <summary>
    ///     Delivers the pending and failed envelopes that exist when the call starts, and only those envelopes.
    /// </summary>
    /// <param name="ignoreVisibilityDelay">
    ///     When <see langword="true" />, envelopes whose <see cref="OutboxEnvelope.VisibleAfter" /> is in the future
    ///     are delivered at once; otherwise only currently visible envelopes are captured.
    /// </param>
    /// <param name="maxVisibilityAhead">
    ///     The furthest future visibility timestamp to capture, measured from the provider clock; captured envelopes
    ///     must be visible at or before that bound. When <see langword="null" /> and
    ///     <paramref name="ignoreVisibilityDelay" /> is <see langword="false" />, only currently visible envelopes
    ///     are captured.
    /// </param>
    /// <param name="cancellationToken">A token that cancels delivery.</param>
    /// <returns>The pass result for the one captured hop.</returns>
    /// <remarks>
    ///     Envelopes staged by reactions while this hop runs stay pending, which keeps one-hop reaction assertions
    ///     deterministic. The call first waits for tracked background immediate dispatches to finish when the host
    ///     registered an <see cref="IOutboxImmediateDispatchMonitor" />.
    /// </remarks>
    public async Task<ProcessorPassResult> DeliverOneHopAsync(
        bool ignoreVisibilityDelay = false,
        TimeSpan? maxVisibilityAhead = null,
        CancellationToken cancellationToken = default)
    {
        if (maxVisibilityAhead is { } ahead)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(ahead, TimeSpan.Zero);
        }

        await TargetedOutboxDelivery.WaitForInFlightAsync(_services, cancellationToken).ConfigureAwait(false);

        var messageIds = await CaptureAsync(ignoreVisibilityDelay, maxVisibilityAhead, cancellationToken).ConfigureAwait(false);

        return await DeliverCapturedAsync(messageIds, ignoreVisibilityDelay, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Delivers captured outbox envelopes pass by pass until no captured work remains visible.
    /// </summary>
    /// <param name="ignoreVisibilityDelay">
    ///     When <see langword="true" />, envelopes whose <see cref="OutboxEnvelope.VisibleAfter" /> is in the future
    ///     are flushed at once on every pass; otherwise each pass captures only currently visible envelopes.
    /// </param>
    /// <param name="maxVisibilityAhead">
    ///     The furthest future visibility timestamp to capture on each pass, measured from the provider clock.
    /// </param>
    /// <param name="maxPasses">The maximum number of passes before the drain fails.</param>
    /// <param name="cancellationToken">A token that cancels the drain.</param>
    /// <returns>The aggregate drain result across every executed pass, including the final idle pass.</returns>
    /// <remarks>
    ///     Each pass recaptures pending and failed envelopes, so follow-on envelopes staged by one pass are delivered
    ///     by a later pass. With <paramref name="ignoreVisibilityDelay" /> set, failed envelopes are recaptured on
    ///     the next pass regardless of their retry visibility, and a workload that never settles fails when the pass
    ///     budget runs out. Every pass first waits for tracked background immediate dispatches to finish.
    /// </remarks>
    public async Task<ProcessorDrainResult> DrainAllAsync(
        bool ignoreVisibilityDelay = false,
        TimeSpan? maxVisibilityAhead = null,
        int maxPasses = 100,
        CancellationToken cancellationToken = default)
    {
        if (maxVisibilityAhead is { } ahead)
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(ahead, TimeSpan.Zero);
        }

        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxPasses, 0);

        var stopwatch = Stopwatch.StartNew();
        var passes = 0;
        var leasedCount = 0;
        var succeededCount = 0;
        var failedCount = 0;
        var deadLetteredCount = 0;

        while (true)
        {
            await TargetedOutboxDelivery.WaitForInFlightAsync(_services, cancellationToken).ConfigureAwait(false);

            var messageIds = await CaptureAsync(ignoreVisibilityDelay, maxVisibilityAhead, cancellationToken)
                .ConfigureAwait(false);

            if (messageIds.Count == 0)
            {
                passes++;
                break;
            }

            if (passes >= maxPasses)
            {
                throw new InvalidOperationException(
                    $"Outbox drain ran {maxPasses} passes and envelopes are still captured for delivery. "
                    + "Increase maxPasses, or check retry and backoff configuration for messages that never settle.");
            }

            var pass = await DeliverCapturedAsync(messageIds, ignoreVisibilityDelay, cancellationToken).ConfigureAwait(false);
            passes++;
            leasedCount += pass.LeasedCount;
            succeededCount += pass.SucceededCount;
            failedCount += pass.FailedCount;
            deadLetteredCount += pass.DeadLetteredCount;
        }

        stopwatch.Stop();

        return new ProcessorDrainResult
        {
            Passes = passes,
            LeasedCount = leasedCount,
            SucceededCount = succeededCount,
            FailedCount = failedCount,
            DeadLetteredCount = deadLetteredCount,
            ElapsedTime = stopwatch.Elapsed
        };
    }

    /// <summary>
    ///     Replays one already-published envelope through the registered dispatcher with its exact stored bytes.
    /// </summary>
    /// <param name="messageId">The identifier of the published envelope to replay.</param>
    /// <param name="cancellationToken">A token that cancels the replay dispatch.</param>
    /// <returns>A task that completes when subscribers have observed the replayed envelope.</returns>
    /// <remarks>
    ///     The stored row is never mutated: the replay dispatches a copy carrying the same identifier, contract
    ///     name, contract version, and payload, and persists nothing. Use it to prove at-least-once delivery
    ///     idempotency through the real dispatcher instead of re-sending the downstream command by hand.
    /// </remarks>
    /// <exception cref="InvalidOperationException">
    ///     No envelope exists for <paramref name="messageId" />, or the envelope is not in the
    ///     <see cref="OutboxStatus.Published" /> state.
    /// </exception>
    public async Task RedeliverAsync(Guid messageId, CancellationToken cancellationToken = default)
    {
        var envelopes = await QueryAllAsync(
            new OutboxMessageFilter { MessageId = messageId },
            cancellationToken).ConfigureAwait(false);

        if (envelopes.Count == 0)
        {
            throw new InvalidOperationException(
                $"No outbox envelope with id '{messageId}' exists. Stage the message and drain it before redelivery.");
        }

        var envelope = envelopes[0];

        if (envelope.Status != OutboxStatus.Published)
        {
            throw new InvalidOperationException(
                $"Outbox envelope '{messageId}' is in status '{envelope.Status}'. "
                + "RedeliverAsync replays Published envelopes only; drain pending or failed envelopes instead.");
        }

        var dispatcher = _services.GetService<IOutboxDispatcher>()
            ?? throw new InvalidOperationException(
                "Outbox test redelivery requires IOutboxDispatcher in the service provider. "
                + "Register an outbox dispatcher (in-process or transport) before replaying envelopes.");

        await dispatcher.DispatchAsync(envelope with { }, OutboxDispatchKind.Background, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Reads the typed envelopes for one status slice, deserializing each payload with the registered serializer.
    /// </summary>
    /// <typeparam name="TEvent">The concrete event type to read.</typeparam>
    /// <param name="statuses">The envelope statuses to match, or <see langword="null" /> for every status.</param>
    /// <param name="tenantId">The tenant to match, passed to the store filter unchanged.</param>
    /// <param name="handler">The per-handler delivery name to match, or <see langword="null" /> for every handler.</param>
    /// <param name="cancellationToken">A token that cancels the read.</param>
    /// <returns>The matching typed envelopes in store query order.</returns>
    private async Task<IReadOnlyList<OutboxTestEnvelope<TEvent>>> ReadTypedAsync<TEvent>(
        IReadOnlyList<OutboxStatus>? statuses,
        string? tenantId,
        string? handler,
        CancellationToken cancellationToken)
        where TEvent : notnull
    {
        var contract = _services.GetService<IContractReader>()?.TryGetContract(typeof(TEvent));
        var filter = new OutboxMessageFilter
        {
            Statuses = statuses,
            TenantId = tenantId,
            ContractName = contract?.Name
        };

        var envelopes = await QueryAllAsync(filter, cancellationToken).ConfigureAwait(false);
        var serializer = ResolveSerializer();
        List<OutboxTestEnvelope<TEvent>> results = [];

        foreach (var envelope in envelopes)
        {
            if (handler is not null && !string.Equals(envelope.Handler, handler, StringComparison.Ordinal))
            {
                continue;
            }

            var typed = await DeserializeAsync<TEvent>(envelope, serializer, skipFailures: contract is null, cancellationToken)
                .ConfigureAwait(false);

            if (typed is not null)
            {
                results.Add(typed);
            }
        }

        return results;
    }

    /// <summary>
    ///     Deserializes one stored payload as <typeparamref name="TEvent" />.
    /// </summary>
    /// <typeparam name="TEvent">The concrete event type to deserialize into.</typeparam>
    /// <param name="envelope">The stored envelope carrying the payload.</param>
    /// <param name="serializer">The serializer registered with the test host.</param>
    /// <param name="skipFailures">
    ///     When <see langword="true" />, a payload that does not deserialize as <typeparamref name="TEvent" />
    ///     yields <see langword="null" /> instead of throwing.
    /// </param>
    /// <param name="cancellationToken">A token that cancels deserialization.</param>
    /// <returns>The paired typed envelope, or <see langword="null" /> when skipped.</returns>
    private static async Task<OutboxTestEnvelope<TEvent>?> DeserializeAsync<TEvent>(
        OutboxEnvelope envelope,
        IMessageSerializer serializer,
        bool skipFailures,
        CancellationToken cancellationToken)
        where TEvent : notnull
    {
        try
        {
            var deserialized = await serializer.DeserializeAsync(typeof(TEvent), envelope.Payload, cancellationToken)
                .ConfigureAwait(false);

            if (deserialized is TEvent typed)
            {
                return new OutboxTestEnvelope<TEvent>(typed, envelope);
            }

            if (skipFailures)
            {
                return default;
            }

            throw new InvalidOperationException(
                $"Outbox envelope '{envelope.Id}' (contract '{envelope.ContractName}' version {envelope.ContractVersion}) "
                + $"deserialized as '{deserialized?.GetType().FullName ?? "null"}' instead of '{typeof(TEvent).FullName}'.");
        }
#pragma warning disable CA1031 // Serializer implementations surface unrelated exception types for malformed payloads; the read either skips or wraps them.
        catch (Exception exception) when (exception is not InvalidOperationException)
#pragma warning restore CA1031
        {
            if (skipFailures && !cancellationToken.IsCancellationRequested)
            {
                return default;
            }

            if (cancellationToken.IsCancellationRequested && exception is OperationCanceledException)
            {
                throw;
            }

            throw new InvalidOperationException(
                $"Outbox envelope '{envelope.Id}' (contract '{envelope.ContractName}' version {envelope.ContractVersion}) "
                + $"could not be deserialized as '{typeof(TEvent).FullName}': {exception.Message}",
                exception);
        }
    }

    /// <summary>
    ///     Queries every envelope matching the supplied filter across all store pages.
    /// </summary>
    /// <param name="filter">The predicates applied to stored rows.</param>
    /// <param name="cancellationToken">A token that cancels the query.</param>
    /// <returns>Every matching envelope in store query order.</returns>
    private async Task<IReadOnlyList<OutboxEnvelope>> QueryAllAsync(
        OutboxMessageFilter filter,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(filter);

        var manager = _services.GetService<IOutboxManager>();
        var queryStore = _services.GetService<IOutboxMessageQuery>();

        if (manager is null && queryStore is null)
        {
            throw new InvalidOperationException(
                "Outbox test reads require IOutboxManager or IOutboxMessageQuery in the service provider. "
                + "Register the outbox module and a store so the harness can query staged envelopes.");
        }

        List<OutboxEnvelope> results = [];
        string? cursor = null;

        while (true)
        {
            var pageRequest = new OutboxMessagePageRequest { PageSize = QueryPageSize, Cursor = cursor };
            OutboxMessagePage page;

            if (manager is not null)
            {
                page = await manager.QueryAsync(filter, pageRequest, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                page = await queryStore!.QueryAsync(filter, pageRequest, cancellationToken).ConfigureAwait(false);
            }

            results.AddRange(page.Items);

            if (!page.HasMore)
            {
                break;
            }

            if (page.NextCursor is null || string.Equals(page.NextCursor, cursor, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "Outbox query reported more pages but returned a cursor that does not advance. "
                    + "The registered store query implementation is not honoring keyset pagination.");
            }

            cursor = page.NextCursor;
        }

        return results;
    }

    /// <summary>
    ///     Captures the identifiers of pending and failed envelopes inside the visibility bound.
    /// </summary>
    /// <param name="ignoreVisibilityDelay">Whether future visibility timestamps are ignored.</param>
    /// <param name="maxVisibilityAhead">The furthest future visibility timestamp to capture, or <see langword="null" />.</param>
    /// <param name="cancellationToken">A token that cancels the capture query.</param>
    /// <returns>The captured envelope identifiers in store query order.</returns>
    private async Task<IReadOnlyList<Guid>> CaptureAsync(
        bool ignoreVisibilityDelay,
        TimeSpan? maxVisibilityAhead,
        CancellationToken cancellationToken)
    {
        var envelopes = await QueryAllAsync(
            new OutboxMessageFilter { Statuses = [OutboxStatus.Pending, OutboxStatus.Failed] },
            cancellationToken).ConfigureAwait(false);

        if (ignoreVisibilityDelay && maxVisibilityAhead is null)
        {
            return envelopes.Select(static envelope => envelope.Id).ToArray();
        }

        var cutoff = ResolveClock().GetUtcNow().Add(maxVisibilityAhead ?? TimeSpan.Zero);
        List<Guid> messageIds = [];

        foreach (var envelope in envelopes)
        {
            if (envelope.VisibleAfter is null || envelope.VisibleAfter <= cutoff)
            {
                messageIds.Add(envelope.Id);
            }
        }

        return messageIds;
    }

    /// <summary>
    ///     Delivers one captured snapshot through targeted leasing when the host registered those roles,
    ///     and through processor passes otherwise.
    /// </summary>
    /// <param name="messageIds">The captured envelope identifiers.</param>
    /// <param name="ignoreVisibilityDelay">Whether the capture ignored future visibility timestamps.</param>
    /// <param name="cancellationToken">A token that cancels delivery.</param>
    /// <returns>The pass result for the captured snapshot.</returns>
    private async Task<ProcessorPassResult> DeliverCapturedAsync(
        IReadOnlyList<Guid> messageIds,
        bool ignoreVisibilityDelay,
        CancellationToken cancellationToken)
    {
        var targetedAvailable = _services.GetService<IOutboxTargetedLeaseStore>() is not null
            && _services.GetService<IOutboxDispatcher>() is not null
            && _services.GetService<IOutboxStateWriter>() is not null;

        if (targetedAvailable)
        {
            return await TargetedOutboxDelivery.DeliverAsync(_services, messageIds, cancellationToken)
                .ConfigureAwait(false);
        }

        return await DeliverWithProcessorAsync(messageIds, ignoreVisibilityDelay, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Delivers one captured snapshot through repeated <see cref="IOutboxProcessor" /> passes.
    /// </summary>
    /// <param name="messageIds">The captured envelope identifiers.</param>
    /// <param name="ignoreVisibilityDelay">Whether the capture ignored future visibility timestamps.</param>
    /// <param name="cancellationToken">A token that cancels delivery.</param>
    /// <returns>The aggregate pass result across the passes that settled the snapshot.</returns>
    /// <remarks>
    ///     The fallback can only deliver rows the processor leases as visible, so ignored visibility requires the
    ///     targeted lease roles and fails fast instead of silently skipping future-visible envelopes.
    /// </remarks>
    private async Task<ProcessorPassResult> DeliverWithProcessorAsync(
        IReadOnlyList<Guid> messageIds,
        bool ignoreVisibilityDelay,
        CancellationToken cancellationToken)
    {
        if (ignoreVisibilityDelay)
        {
            throw new InvalidOperationException(
                "Ignoring visibility delay requires IOutboxTargetedLeaseStore, IOutboxDispatcher, and "
                + "IOutboxStateWriter in the service provider so the harness can lease future-visible envelopes "
                + "directly. Register an outbox store that implements targeted leasing.");
        }

        var processor = _services.GetService<IOutboxProcessor>()
            ?? throw new InvalidOperationException(
                "Outbox test delivery requires IOutboxProcessor or the targeted lease roles "
                + "(IOutboxTargetedLeaseStore, IOutboxDispatcher, IOutboxStateWriter) in the service provider.");

        var stopwatch = Stopwatch.StartNew();
        var leasedCount = 0;
        var succeededCount = 0;
        var failedCount = 0;
        var deadLetteredCount = 0;
        var settled = messageIds.Count == 0;

        for (var passIndex = 0; passIndex < MaxFallbackPasses && !settled; passIndex++)
        {
            var pass = await processor.ProcessPendingAsync(cancellationToken).ConfigureAwait(false);
            leasedCount += pass.LeasedCount;
            succeededCount += pass.SucceededCount;
            failedCount += pass.FailedCount;
            deadLetteredCount += pass.DeadLetteredCount;

            if (pass.LeasedCount == 0)
            {
                settled = true;
                break;
            }

            var remaining = await QueryAllAsync(
                new OutboxMessageFilter
                {
                    MessageIds = messageIds,
                    Statuses = [OutboxStatus.Pending, OutboxStatus.Failed]
                },
                cancellationToken).ConfigureAwait(false);

            var now = ResolveClock().GetUtcNow();
            settled = !remaining.Any(envelope => envelope.VisibleAfter is null || envelope.VisibleAfter <= now);
        }

        if (!settled)
        {
            throw new InvalidOperationException(
                $"Captured outbox envelopes did not settle within {MaxFallbackPasses} processor passes. "
                + "Increase the processor batch handling or check retry configuration for messages that never settle.");
        }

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

    /// <summary>
    ///     Resolves the serializer the harness deserializes payloads with.
    /// </summary>
    /// <returns>The registered <see cref="IMessageSerializer" />.</returns>
    private IMessageSerializer ResolveSerializer()
    {
        return _services.GetService<IMessageSerializer>()
            ?? throw new InvalidOperationException(
                "Outbox test reads require IMessageSerializer in the service provider. "
                + "Register the messaging serializer the host uses to write envelopes.");
    }

    /// <summary>
    ///     Resolves the clock the harness compares visibility timestamps against.
    /// </summary>
    /// <returns>The registered <see cref="TimeProvider" />, or <see cref="TimeProvider.System" /> when none is registered.</returns>
    private TimeProvider ResolveClock()
    {
        return _services.GetService<TimeProvider>() ?? TimeProvider.System;
    }
}
