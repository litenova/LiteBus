using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.DurableMessaging;
using LiteBus.Outbox.Abstractions;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.OutboxIntegration;

/// <summary>
///     Schedules saga wakeups through the outbox and cancels them by schedule key.
/// </summary>
/// <remarks>
///     <para>
///         Each wakeup is an ordinary outbox event deferred through outbox visibility and stamped with its schedule
///         key. Scheduling a key again purges its pending rows before enqueueing the replacement, and cancelling a
///         key purges its pending rows, so a superseded or cancelled key never delivers. Rows are the durable record:
///         the in-memory map only avoids a store scan on the fast path, and a restart falls back to the scan.
///     </para>
///     <para>
///         A leased row cannot be purged, so a wakeup leased by a processor pass just before a supersede or cancel
///         still delivers once. The delivery hook still suppresses it when its saga already completed.
///     </para>
/// </remarks>
public sealed class SagaScheduler : ISagaScheduler
{
    /// <summary>
    ///     The statuses a scheduled wakeup may still hold when a schedule or cancel removes it.
    /// </summary>
    private static readonly IReadOnlyList<OutboxStatus> SchedulableStatuses =
        [OutboxStatus.Pending, OutboxStatus.Failed];

    /// <summary>
    ///     The page size used when scanning stored rows for one schedule key.
    /// </summary>
    private const int ScanPageSize = 100;

    /// <summary>
    ///     The synchronization object that guards <see cref="_keyGates" /> registration and removal.
    /// </summary>
    private readonly object _keyGateSync = new();

    /// <summary>
    ///     The per-key gates that serialize concurrent schedule and cancel operations for the same schedule key.
    /// </summary>
    private readonly Dictionary<string, KeyGate> _keyGates = new(StringComparer.Ordinal);

    /// <summary>
    ///     Maps schedule keys to the outbox message identifier of their latest wakeup, for the fast removal path.
    /// </summary>
    private readonly ConcurrentDictionary<string, Guid> _scheduledMessageIds = new(StringComparer.Ordinal);

    /// <summary>
    ///     Gets the writer used to enqueue scheduled wakeups.
    /// </summary>
    private readonly IOutbox _outbox;

    /// <summary>
    ///     Gets the query used to find stored rows for one schedule key after a restart.
    /// </summary>
    private readonly IOutboxMessageQuery _messageQuery;

    /// <summary>
    ///     Gets the store used to remove superseded and cancelled wakeups.
    /// </summary>
    private readonly IOutboxPurgeStore _purgeStore;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SagaScheduler" /> class.
    /// </summary>
    /// <param name="outbox">The writer used to enqueue scheduled wakeups.</param>
    /// <param name="messageQuery">The query used to find stored rows for one schedule key after a restart.</param>
    /// <param name="purgeStore">The store used to remove superseded and cancelled wakeups.</param>
    public SagaScheduler(
        IOutbox outbox,
        IOutboxMessageQuery messageQuery,
        IOutboxPurgeStore purgeStore)
    {
        ArgumentNullException.ThrowIfNull(outbox);
        ArgumentNullException.ThrowIfNull(messageQuery);
        ArgumentNullException.ThrowIfNull(purgeStore);

        _outbox = outbox;
        _messageQuery = messageQuery;
        _purgeStore = purgeStore;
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

        return ExecuteWithKeyGateAsync(
            key,
            async () =>
            {
                await RemoveScheduledAsync(key, cancellationToken).ConfigureAwait(false);

                var metadata = OutboxEnqueueMetadata.Immediate with
                {
                    Visibility = new MessageVisibility.After(delay),
                    Idempotency = new Idempotency.Keyed(SagaScheduleMarker.IdempotencyKeyFor(key)),
                    Trace = SagaScheduleMarker.ScheduleTrace(key),
                    Tenant = ResolveTenant(message)
                };

                var receipt = await _outbox.EnqueueAsync(
                        OutboxEnqueueItem<TMessage>.From(message, metadata),
                        cancellationToken)
                    .ConfigureAwait(false);

                _scheduledMessageIds[key] = receipt.Id;
            },
            cancellationToken);
    }

    /// <inheritdoc />
    public Task CancelScheduledAsync(string key, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);

        return ExecuteWithKeyGateAsync(
            key,
            () => RemoveScheduledAsync(key, cancellationToken),
            cancellationToken);
    }

    /// <summary>
    ///     Removes the pending wakeups stored under one schedule key.
    /// </summary>
    /// <param name="key">The stable schedule key whose pending wakeups never deliver.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the pending wakeups are removed.</returns>
    private async Task RemoveScheduledAsync(string key, CancellationToken cancellationToken)
    {
        List<Guid> messageIds = [];

        // Fast path: a map hit names the latest wakeup stored for the key in this process, so the stored rows
        // do not need a scan. The scan runs only on a miss, after a restart or for a key another process stored.
        if (_scheduledMessageIds.TryRemove(key, out var knownMessageId))
        {
            messageIds.Add(knownMessageId);
        }
        else
        {
            messageIds.AddRange(await FindScheduledMessageIdsAsync(key, cancellationToken).ConfigureAwait(false));
        }

        if (messageIds.Count == 0)
        {
            return;
        }

        await _purgeStore.PurgeAsync(
                new OutboxMessageFilter
                {
                    Statuses = SchedulableStatuses,
                    MessageIds = messageIds
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Finds the stored pending wakeups for one schedule key by scanning stored rows.
    /// </summary>
    /// <param name="key">The stable schedule key to find.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The message identifiers of the stored pending wakeups.</returns>
    private async Task<IReadOnlyList<Guid>> FindScheduledMessageIdsAsync(string key, CancellationToken cancellationToken)
    {
        var scheduleKey = SagaScheduleMarker.IdempotencyKeyFor(key);
        List<Guid> messageIds = [];
        string? cursor = null;

        do
        {
            var page = await _messageQuery.QueryAsync(
                    new OutboxMessageFilter { Statuses = SchedulableStatuses },
                    new OutboxMessagePageRequest { PageSize = ScanPageSize, Cursor = cursor },
                    cancellationToken)
                .ConfigureAwait(false);

            foreach (var envelope in page.Items)
            {
                if (string.Equals(envelope.IdempotencyKey, scheduleKey, StringComparison.Ordinal))
                {
                    messageIds.Add(envelope.Id);
                }
            }

            cursor = page.HasMore ? page.NextCursor : null;
        }
        while (cursor is not null);

        return messageIds;
    }

    /// <summary>
    ///     Resolves the tenant metadata stored with a scheduled wakeup from the message payload when present, or
    ///     otherwise from the ambient execution identity.
    /// </summary>
    /// <param name="message">The scheduled message whose payload may carry an explicit tenant identifier.</param>
    /// <returns>The explicit or ambient tenant when one is known; otherwise, unscoped metadata.</returns>
    private static TenantScope ResolveTenant(object message)
    {
        if (message is SagaOrchestratorWakeup { TenantId: { } tenant } && !string.IsNullOrWhiteSpace(tenant))
        {
            return new TenantScope.Isolated(tenant);
        }

        var tenantId = AmbientExecutionContext.GetCurrentOrDefault()?.Identity.TenantId;

        return string.IsNullOrWhiteSpace(tenantId)
            ? TenantScope.Unscoped.Instance
            : new TenantScope.Isolated(tenantId);
    }

    /// <summary>
    ///     Executes an asynchronous operation inside the serialization gate for one schedule key.
    /// </summary>
    /// <param name="key">The schedule key whose concurrent schedule and cancel operations are serialized.</param>
    /// <param name="operation">The operation to execute while holding the gate for <paramref name="key" />.</param>
    /// <param name="cancellationToken">A token that cancels waiting for the gate or the operation.</param>
    /// <returns>A task that completes when the operation finishes and the gate is released.</returns>
    private async Task ExecuteWithKeyGateAsync(
        string key,
        Func<Task> operation,
        CancellationToken cancellationToken)
    {
        var gate = AcquireKeyGate(key);

        try
        {
            await gate.Semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                await operation().ConfigureAwait(false);
            }
            finally
            {
                gate.Semaphore.Release();
            }
        }
        finally
        {
            ReleaseKeyGate(key, gate);
        }
    }

    /// <summary>
    ///     Gets or creates the serialization gate for one schedule key and records one active waiter.
    /// </summary>
    /// <param name="key">The schedule key to lock.</param>
    /// <returns>The gate registration for <paramref name="key" />.</returns>
    private KeyGate AcquireKeyGate(string key)
    {
        lock (_keyGateSync)
        {
            if (!_keyGates.TryGetValue(key, out var gate))
            {
                gate = new KeyGate();
                _keyGates[key] = gate;
            }

            gate.WaiterCount++;
            return gate;
        }
    }

    /// <summary>
    ///     Removes one waiter registration and disposes an idle schedule-key gate.
    /// </summary>
    /// <param name="key">The schedule key to release.</param>
    /// <param name="gate">The gate registration acquired for <paramref name="key" />.</param>
    private void ReleaseKeyGate(string key, KeyGate gate)
    {
        lock (_keyGateSync)
        {
            gate.WaiterCount--;

            if (gate.WaiterCount == 0 && _keyGates.Remove(key))
            {
                gate.Semaphore.Dispose();
            }
        }
    }

    /// <summary>
    ///     Tracks one per-key semaphore and its active owners and waiters.
    /// </summary>
    private sealed class KeyGate
    {
        /// <summary>
        ///     Gets the semaphore that serializes operations for one schedule key.
        /// </summary>
        internal SemaphoreSlim Semaphore { get; } = new(1, 1);

        /// <summary>
        ///     Gets or sets the number of active owners and waiters for this gate.
        /// </summary>
        internal int WaiterCount { get; set; }
    }
}
