using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Processing;
using LiteBus.Messaging.Processing;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LiteBus.Inbox;

/// <summary>
///     Pipelined processor that leases a batch, dispatches across parallel workers, and persists each terminal outcome
///     immediately.
/// </summary>
/// <remarks>
///     <para>
///         Each pass leases one batch and runs one worker per envelope, limited to
///         <see cref="ProcessorOptions.DispatcherConcurrency" /> concurrent dispatches by a pass-owned
///         <see cref="SemaphoreSlim" /> and awaited together with <c>Task.WhenAll</c>. Lease heartbeat renewal runs
///         while dispatch is in progress so slow handlers retain ownership until they finish.
///     </para>
///     <para>
///         Successful dispatch runs <c>AfterDispatch</c> hooks while the lease is still held, then persists terminal
///         state. Hook failures dead-letter the message without re-running the handler. When lease renewal fails, a
///         dispatcher that observes heartbeat cancellation leaves the row untouched with no outcome persisted and no
///         release attempted, so the pass under-reports that envelope; only a dispatcher that ignores the heartbeat
///         cancellation and returns normally persists a retryable <c>Failed</c> outcome. A dispatch cancelled by
///         shutdown releases its lease without spending an attempt when the store implements release; drain never
///         cancels dispatch, so a drained pass completes and persists in-flight envelopes normally.
///     </para>
/// </remarks>
public sealed class PipelinedInboxProcessor : IInboxProcessor
{
    private readonly PipelinedMessageProcessor<InboxEnvelope, InboxProcessorOptions> _processor;

    /// <summary>
    ///     Creates a pipelined processor from lease store, state writer, dispatcher, options, clock, and hooks.
    /// </summary>
    /// <param name="leaseStore">Lease store that claims and renews envelope ownership during processing.</param>
    /// <param name="stateWriter">State writer that persists terminal envelope transitions.</param>
    /// <param name="dispatcher">Dispatcher that executes each leased envelope.</param>
    /// <param name="options">Batch, lease, owner, and retry settings for the processor.</param>
    /// <param name="clock">Clock used for leasing and retry timestamps.</param>
    /// <param name="hooks">Processor envelope hooks invoked around dispatch.</param>
    /// <param name="logger">Optional logger for lease, pass, and dispatch diagnostics.</param>
    /// <param name="dispatchScopeFactory">Optional scope factory used to resolve scoped handlers per message.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="leaseStore" />, <paramref name="stateWriter" />, <paramref name="dispatcher" />,
    ///     <paramref name="options" />, <paramref name="clock" />, or <paramref name="hooks" />
    ///     is <see langword="null" />.
    /// </exception>
    public PipelinedInboxProcessor(
        IInboxLeaseStore leaseStore,
        IInboxStateWriter stateWriter,
        IInboxDispatcher dispatcher,
        InboxProcessorOptions options,
        TimeProvider clock,
        IReadOnlyList<IProcessorEnvelopeHook> hooks,
        ILogger<PipelinedInboxProcessor>? logger = null,
        IMessageDispatchScopeFactory? dispatchScopeFactory = null)
    {
        ArgumentNullException.ThrowIfNull(leaseStore);
        ArgumentNullException.ThrowIfNull(stateWriter);
        ArgumentNullException.ThrowIfNull(dispatcher);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(hooks);

        InboxProcessorFactory.ValidateOptions(options);

        var resolvedLogger = logger ?? NullLogger<PipelinedInboxProcessor>.Instance;

        var operations = new InboxPipelinedMessageProcessorOperations(
            leaseStore,
            stateWriter,
            dispatcher,
            clock,
            hooks,
            resolvedLogger,
            dispatchScopeFactory);

        _processor = new PipelinedMessageProcessor<InboxEnvelope, InboxProcessorOptions>(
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
