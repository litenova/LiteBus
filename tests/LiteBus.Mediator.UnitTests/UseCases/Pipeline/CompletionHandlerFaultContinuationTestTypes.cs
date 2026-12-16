using System.Collections.Concurrent;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Mediator.UnitTests.UseCases.Pipeline;

/// <summary>
///     A command whose main handler fails when the test asks it to.
/// </summary>
internal sealed class FaultContinuationCommand : ICommand
{
    /// <summary>
    ///     Gets or sets a value indicating whether the main handler throws.
    /// </summary>
    public bool ShouldThrow { get; set; }
}

/// <summary>
///     Succeeds unless the command asks it to throw.
/// </summary>
internal sealed class FaultContinuationCommandHandler : ICommandHandler<FaultContinuationCommand>
{
    /// <inheritdoc />
    public Task HandleAsync(FaultContinuationCommand message, CancellationToken cancellationToken = default)
    {
        if (message.ShouldThrow)
        {
            throw new InvalidOperationException("handler failed");
        }

        return Task.CompletedTask;
    }
}

/// <summary>
///     Records the order in which completion handlers ran during one test.
/// </summary>
internal sealed class FaultContinuationRecorder
{
    /// <summary>
    ///     Gets the names of the completion handlers that ran, in run order.
    /// </summary>
    public ConcurrentQueue<string> Observed { get; } = new();
}

/// <summary>
///     A completion handler at the default priority that records that it ran, then faults.
/// </summary>
internal sealed class FaultContinuationEarlyThrowingCompletionHandler : ICommandCompletionHandler<FaultContinuationCommand>
{
    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly FaultContinuationRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FaultContinuationEarlyThrowingCompletionHandler" /> class.
    /// </summary>
    /// <param name="recorder">The recorder shared with the test.</param>
    public FaultContinuationEarlyThrowingCompletionHandler(FaultContinuationRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <inheritdoc />
    public Task HandleCompletionAsync(MessageCompletionContext<FaultContinuationCommand> context, CancellationToken cancellationToken)
    {
        _recorder.Observed.Enqueue("early");
        throw new NotSupportedException("early completion failed");
    }
}

/// <summary>
///     A completion handler at the unit-of-work priority that records that it ran, then faults.
/// </summary>
[HandlerPriority(HandlerPriorities.UnitOfWork)]
internal sealed class FaultContinuationMiddleThrowingCompletionHandler : ICommandCompletionHandler<FaultContinuationCommand>
{
    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly FaultContinuationRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FaultContinuationMiddleThrowingCompletionHandler" /> class.
    /// </summary>
    /// <param name="recorder">The recorder shared with the test.</param>
    public FaultContinuationMiddleThrowingCompletionHandler(FaultContinuationRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <inheritdoc />
    public Task HandleCompletionAsync(MessageCompletionContext<FaultContinuationCommand> context, CancellationToken cancellationToken)
    {
        _recorder.Observed.Enqueue("middle");
        throw new InvalidOperationException("middle completion failed");
    }
}

/// <summary>
///     A completion handler at the hold-release priority that stands in for hold release.
/// </summary>
/// <remarks>
///     It runs after the unit-of-work priority, so a fault in an earlier handler would skip it under the old
///     stop-at-first-fault behavior and leave held gates owned.
/// </remarks>
[HandlerPriority(HandlerPriorities.HoldRelease)]
internal sealed class FaultContinuationLateCompletionHandler : ICommandCompletionHandler<FaultContinuationCommand>
{
    /// <summary>
    ///     The recorder shared with the test.
    /// </summary>
    private readonly FaultContinuationRecorder _recorder;

    /// <summary>
    ///     Initializes a new instance of the <see cref="FaultContinuationLateCompletionHandler" /> class.
    /// </summary>
    /// <param name="recorder">The recorder shared with the test.</param>
    public FaultContinuationLateCompletionHandler(FaultContinuationRecorder recorder)
    {
        _recorder = recorder;
    }

    /// <inheritdoc />
    public Task HandleCompletionAsync(MessageCompletionContext<FaultContinuationCommand> context, CancellationToken cancellationToken)
    {
        _recorder.Observed.Enqueue("late");
        return Task.CompletedTask;
    }
}
