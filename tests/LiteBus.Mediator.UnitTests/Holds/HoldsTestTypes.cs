using System.Collections.Generic;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Mediator.UnitTests.Holds;

/// <summary>
///     Coordinates a blocking hold test command with the test: the handler signals entry, then waits for release.
/// </summary>
internal sealed class HoldGateCoordinator
{
    /// <summary>
    ///     The number of handlers that entered while the gate stayed closed.
    /// </summary>
    private int _entries;

    /// <summary>
    ///     Completes when the first handler enters.
    /// </summary>
    public TaskCompletionSource<bool> FirstInside { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    ///     Completes when two handlers are inside at once.
    /// </summary>
    public TaskCompletionSource<bool> BothInside { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    ///     Completes when the test lets waiting handlers finish.
    /// </summary>
    public TaskCompletionSource<bool> Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    ///     Signals that one more handler entered while the gate stayed closed.
    /// </summary>
    public void SignalEntered()
    {
        if (Interlocked.Increment(ref _entries) >= 2)
        {
            BothInside.TrySetResult(true);
        }

        FirstInside.TrySetResult(true);
    }
}

/// <summary>
///     A command holding one exclusive key, used to assert that a competing mediation waits for release.
/// </summary>
internal sealed class BlockingExclusiveCommand : ICommand
{
    /// <summary>
    ///     Gets or sets the ledger the command holds exclusively.
    /// </summary>
    public string Key { get; set; } = "ledger-1";

    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }
}

/// <summary>
///     Handles <see cref="BlockingExclusiveCommand" /> by waiting for the test to release the gate.
/// </summary>
internal sealed class BlockingExclusiveCommandHandler : ICommandHandler<BlockingExclusiveCommand>
{
    /// <summary>
    ///     The coordinator shared with the test.
    /// </summary>
    private readonly HoldGateCoordinator _coordinator;

    /// <summary>
    ///     Initializes a new instance of the <see cref="BlockingExclusiveCommandHandler" /> class.
    /// </summary>
    /// <param name="coordinator">The coordinator shared with the test.</param>
    public BlockingExclusiveCommandHandler(HoldGateCoordinator coordinator)
    {
        _coordinator = coordinator;
    }

    /// <inheritdoc />
    public async Task HandleAsync(BlockingExclusiveCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        _coordinator.SignalEntered();
        await _coordinator.Release.Task.ConfigureAwait(false);
        message.HandlerRan = true;
    }
}

/// <summary>
///     Declares the exclusive hold of <see cref="BlockingExclusiveCommand" /> with a short patience.
/// </summary>
internal sealed class BlockingExclusiveCommandHoldDefinition : IHoldDefinition<BlockingExclusiveCommand>
{
    /// <inheritdoc />
    public HoldDeclaration Hold => HoldDeclaration.Exclusive<BlockingExclusiveCommand>(
        command => command.Key,
        patience: TimeSpan.FromMilliseconds(50));
}

/// <summary>
///     A command holding one shared key, used to assert that shared holders overlap.
/// </summary>
internal sealed class SharedBlockingCommand : ICommand
{
    /// <summary>
    ///     Gets or sets the ledger the command holds in shared mode.
    /// </summary>
    public string Key { get; set; } = "ledger-shared";

    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }
}

/// <summary>
///     Handles <see cref="SharedBlockingCommand" /> by waiting for the test to release the gate.
/// </summary>
internal sealed class SharedBlockingCommandHandler : ICommandHandler<SharedBlockingCommand>
{
    /// <summary>
    ///     The coordinator shared with the test.
    /// </summary>
    private readonly HoldGateCoordinator _coordinator;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SharedBlockingCommandHandler" /> class.
    /// </summary>
    /// <param name="coordinator">The coordinator shared with the test.</param>
    public SharedBlockingCommandHandler(HoldGateCoordinator coordinator)
    {
        _coordinator = coordinator;
    }

    /// <inheritdoc />
    public async Task HandleAsync(SharedBlockingCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        _coordinator.SignalEntered();
        await _coordinator.Release.Task.ConfigureAwait(false);
        message.HandlerRan = true;
    }
}

/// <summary>
///     Declares the shared hold of <see cref="SharedBlockingCommand" />.
/// </summary>
internal sealed class SharedBlockingCommandHoldDefinition : IHoldDefinition<SharedBlockingCommand>
{
    /// <inheritdoc />
    public HoldDeclaration Hold => HoldDeclaration.Shared<SharedBlockingCommand>(command => command.Key);
}

/// <summary>
///     A command holding one exclusive key, used to assert sequential mediations release between runs.
/// </summary>
internal sealed class ExclusiveHoldCommand : ICommand
{
    /// <summary>
    ///     Gets or sets the ledger the command holds exclusively.
    /// </summary>
    public string Key { get; set; } = "ledger-sequential";

    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }
}

/// <summary>
///     Handles <see cref="ExclusiveHoldCommand" />.
/// </summary>
internal sealed class ExclusiveHoldCommandHandler : ICommandHandler<ExclusiveHoldCommand>
{
    /// <inheritdoc />
    public Task HandleAsync(ExclusiveHoldCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        message.HandlerRan = true;
        return Task.CompletedTask;
    }
}

/// <summary>
///     Declares the exclusive hold of <see cref="ExclusiveHoldCommand" />.
/// </summary>
internal sealed class ExclusiveHoldCommandHoldDefinition : IHoldDefinition<ExclusiveHoldCommand>
{
    /// <inheritdoc />
    public HoldDeclaration Hold => HoldDeclaration.Exclusive<ExclusiveHoldCommand>(command => command.Key);
}

/// <summary>
///     A command holding one exclusive key with a custom refusal code, used to assert the code travels to the caller.
/// </summary>
internal sealed class CustomCodeHoldCommand : ICommand
{
    /// <summary>
    ///     Gets or sets the ledger the command holds exclusively.
    /// </summary>
    public string Key { get; set; } = "ledger-custom";

    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }
}

/// <summary>
///     Handles <see cref="CustomCodeHoldCommand" />.
/// </summary>
internal sealed class CustomCodeHoldCommandHandler : ICommandHandler<CustomCodeHoldCommand>
{
    /// <inheritdoc />
    public Task HandleAsync(CustomCodeHoldCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        message.HandlerRan = true;
        return Task.CompletedTask;
    }
}

/// <summary>
///     Declares the exclusive hold of <see cref="CustomCodeHoldCommand" /> with a custom conflict code.
/// </summary>
internal sealed class CustomCodeHoldCommandHoldDefinition : IHoldDefinition<CustomCodeHoldCommand>
{
    /// <summary>
    ///     The custom conflict code the denial carries when the hold times out.
    /// </summary>
    public const string ConflictCode = "test.hold.busy";

    /// <inheritdoc />
    public HoldDeclaration Hold => HoldDeclaration.Exclusive<CustomCodeHoldCommand>(
        command => command.Key,
        patience: TimeSpan.FromMilliseconds(50),
        conflictRefusalCode: ConflictCode);
}

/// <summary>
///     A command holding several keys out of order, used to assert canonical acquisition order.
/// </summary>
internal sealed class MultiHoldCommand : ICommand
{
    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }
}

/// <summary>
///     Handles <see cref="MultiHoldCommand" />.
/// </summary>
internal sealed class MultiHoldCommandHandler : ICommandHandler<MultiHoldCommand>
{
    /// <inheritdoc />
    public Task HandleAsync(MultiHoldCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        message.HandlerRan = true;
        return Task.CompletedTask;
    }
}

/// <summary>
///     Declares the unordered multi-key hold of <see cref="MultiHoldCommand" />.
/// </summary>
internal sealed class MultiHoldCommandHoldDefinition : IHoldDefinition<MultiHoldCommand>
{
    /// <inheritdoc />
    public HoldDeclaration Hold => HoldDeclaration.Multiple<MultiHoldCommand>(
        _ =>
        [
            new HoldKey("zeta", HoldMode.Shared),
            new HoldKey("alpha", HoldMode.Shared),
            new HoldKey("middle", HoldMode.Shared),
            new HoldKey("alpha", HoldMode.Exclusive),
        ]);
}

/// <summary>
///     A command whose handler throws on demand, used to assert holds release after a failure.
/// </summary>
internal sealed class FailingHoldCommand : ICommand
{
    /// <summary>
    ///     Gets or sets the ledger the command holds exclusively.
    /// </summary>
    public string Key { get; set; } = "ledger-failing";

    /// <summary>
    ///     Gets or sets a value indicating whether the handler throws instead of running.
    /// </summary>
    public bool ShouldThrow { get; set; }

    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }
}

/// <summary>
///     Handles <see cref="FailingHoldCommand" />, throwing when the command asks for it.
/// </summary>
internal sealed class FailingHoldCommandHandler : ICommandHandler<FailingHoldCommand>
{
    /// <inheritdoc />
    public Task HandleAsync(FailingHoldCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        if (message.ShouldThrow)
        {
            throw new InvalidOperationException("handler failed");
        }

        message.HandlerRan = true;
        return Task.CompletedTask;
    }
}

/// <summary>
///     Declares the exclusive hold of <see cref="FailingHoldCommand" />.
/// </summary>
internal sealed class FailingHoldCommandHoldDefinition : IHoldDefinition<FailingHoldCommand>
{
    /// <inheritdoc />
    public HoldDeclaration Hold => HoldDeclaration.Exclusive<FailingHoldCommand>(command => command.Key);
}

/// <summary>
///     A command declaring no holds, used to assert undeclared messages mediate unchanged.
/// </summary>
internal sealed class PlainCommand : ICommand
{
    /// <summary>
    ///     Gets or sets a value indicating whether the main handler ran.
    /// </summary>
    public bool HandlerRan { get; set; }
}

/// <summary>
///     Handles <see cref="PlainCommand" />.
/// </summary>
internal sealed class PlainCommandHandler : ICommandHandler<PlainCommand>
{
    /// <inheritdoc />
    public Task HandleAsync(PlainCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        message.HandlerRan = true;
        return Task.CompletedTask;
    }
}

/// <summary>
///     Records the ordered keys each acquisition requested, standing in for an application hold store.
/// </summary>
internal sealed class CapturingHoldProvider : IHoldProvider
{
    /// <summary>
    ///     Gets the ordered keys the most recent acquisition requested, or <see langword="null" /> when none ran.
    /// </summary>
    public IReadOnlyList<HoldKey>? LastOrderedKeys { get; private set; }

    /// <summary>
    ///     Gets the number of acquisitions requested.
    /// </summary>
    public int AcquireCount { get; private set; }

    /// <inheritdoc />
    public Task<IAsyncDisposable> AcquireAsync(
        IReadOnlyList<HoldKey> orderedKeys,
        TimeSpan patience,
        string conflictRefusalCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(orderedKeys);

        LastOrderedKeys = orderedKeys;
        AcquireCount++;
        return Task.FromResult<IAsyncDisposable>(NoopHoldRelease.Instance);
    }

    /// <summary>
    ///     A hold lease that releases nothing, because the capturing provider holds nothing.
    /// </summary>
    private sealed class NoopHoldRelease : IAsyncDisposable
    {
        /// <summary>
        ///     Gets the shared lease instance.
        /// </summary>
        public static NoopHoldRelease Instance { get; } = new();

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
