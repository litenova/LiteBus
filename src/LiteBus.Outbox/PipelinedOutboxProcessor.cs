using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Messaging.Processing;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Outbox;

/// <summary>
///     Pipelined processor that leases a batch, publishes across parallel workers, and persists each terminal outcome
///     immediately.
/// </summary>
/// <remarks>
///     <para>
///         Each pass leases one batch and runs one worker per message, limited to
///         <see cref="ProcessorOptions.DispatcherConcurrency" /> concurrent dispatches by a pass-owned
///         <see cref="SemaphoreSlim" /> and awaited together with <c>Task.WhenAll</c>. Lease heartbeat renewal runs
///         while publication is in progress so slow dispatchers retain ownership until they finish.
///     </para>
///     <para>
///         Successful publication runs <c>AfterDispatch</c> hooks while the lease is still held, then persists terminal
///         state. Hook failures follow <see cref="ProcessorOptions.HookFailurePolicy" />: transport dispatchers default
///         to completing publication despite hook failure; in-process dispatch defaults to dead-lettering without
///         re-publishing. A dispatch cancelled by shutdown releases its lease without spending an attempt when the
///         store implements release; drain never cancels dispatch, so a drained pass completes and persists in-flight
///         messages normally.
///     </para>
/// </remarks>
public sealed class PipelinedOutboxProcessor : IOutboxProcessor
{
    private readonly PipelinedMessageProcessor<OutboxEnvelope, OutboxProcessorOptions> _processor;

    /// <summary>
    ///     Creates a <see cref="PipelinedOutboxProcessor" /> from the supplied lease store, state writer,
    ///     dispatcher, <paramref name="options" />, clock, and <paramref name="hooks" />.
    /// </summary>
    /// <param name="leaseStore">Lease store used to claim and renew message ownership during processing.</param>
    /// <param name="stateWriter">State writer used to persist terminal message transitions.</param>
    /// <param name="dispatcher">Dispatcher used to publish leased messages.</param>
    /// <param name="options">Batch, lease, owner, and retry settings for this processor instance.</param>
    /// <param name="clock">Time provider used for leasing and retry timestamps.</param>
    /// <param name="hooks">Processor envelope hooks invoked around dispatch.</param>
    /// <param name="logger">Logger for lease, pass, and dispatch diagnostics, or <see langword="null" /> to discard it.</param>
    /// <param name="dispatchScopeFactory">Optional scope factory used to resolve scoped dependencies per message.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="leaseStore" />, <paramref name="stateWriter" />, <paramref name="dispatcher" />,
    ///     <paramref name="options" />, <paramref name="clock" />, or <paramref name="hooks" /> is
    ///     <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">
    ///     A batch, lease, concurrency, heartbeat, or retry value in <paramref name="options" /> is outside its
    ///     allowed range.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    ///     The retry backoff in <paramref name="options" /> uses a schedule with no delays.
    /// </exception>
    public PipelinedOutboxProcessor(
        IOutboxLeaseStore leaseStore,
        IOutboxStateWriter stateWriter,
        IOutboxDispatcher dispatcher,
        OutboxProcessorOptions options,
        TimeProvider clock,
        IReadOnlyList<IProcessorEnvelopeHook> hooks,
        ILogger<PipelinedOutboxProcessor>? logger = null,
        IMessageDispatchScopeFactory? dispatchScopeFactory = null)
    {
        ArgumentNullException.ThrowIfNull(leaseStore);
        ArgumentNullException.ThrowIfNull(stateWriter);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(hooks);

        OutboxProcessorFactory.ValidateOptions(options);

        var resolvedLogger = logger ?? NullLogger<PipelinedOutboxProcessor>.Instance;

        var operations = new OutboxPipelinedMessageProcessorOperations(
            leaseStore,
            stateWriter,
            dispatcher,
            clock,
            hooks,
            resolvedLogger,
            dispatchScopeFactory);

        _processor = new PipelinedMessageProcessor<OutboxEnvelope, OutboxProcessorOptions>(
            leaseStore,
            options,
            clock,
            operations,
            resolvedLogger);
    }

    /// <inheritdoc />
    public Task<ProcessorPassResult> ProcessPendingAsync(CancellationToken cancellationToken = default)
    {
        return _processor.ProcessPendingAsync(cancellationToken);
    }
}
