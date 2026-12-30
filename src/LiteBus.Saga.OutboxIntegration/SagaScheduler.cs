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
///         key purges its pending rows, so a superseded or cancelled key never delivers. Storage rows are the durable record;
///         the in-memory map avoids a store scan on the fast path, and a restart falls back to the scan.
///     </para>
///     <para>
///         A leased row cannot be purged, so a wakeup leased by a processor pass before a supersede or cancel
///         still delivers once. The delivery hook still suppresses it when its saga already completed.
///     </para>
/// </remarks>
public sealed class SagaScheduler : ISagaScheduler
{
    private static readonly IReadOnlyList<OutboxStatus> SchedulableStatuses =
        [OutboxStatus.Pending, OutboxStatus.Failed];

    private const int ScanPageSize = 100;

    private readonly object _keyGateSync = new();

    private readonly Dictionary<string, KeyGate> _keyGates = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, Guid> _scheduledMessageIds = new(StringComparer.Ordinal);

    private readonly IOutbox _outbox;

    private readonly IOutboxMessageQuery _messageQuery;

    private readonly IOutboxPurgeStore _purgeStore;

    /// <summary>
    ///     Creates a scheduler that enqueues wakeups through the outbox and purges them by schedule key.
    /// </summary>
    /// <param name="outbox">The writer used to enqueue scheduled wakeups.</param>
    /// <param name="messageQuery">The query used to find stored rows for one schedule key after a restart.</param>
    /// <param name="purgeStore">The store used to remove superseded and cancelled wakeups.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="outbox" />, <paramref name="messageQuery" />, or <paramref name="purgeStore" /> is
    ///     <see langword="null" />.
    /// </exception>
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
        ///     Semaphore that serializes operations for one schedule key.
        /// </summary>
        internal SemaphoreSlim Semaphore { get; } = new(1, 1);

        /// <summary>
        ///     Number of active owners and waiters.
        /// </summary>
        internal int WaiterCount { get; set; }
    }
}
