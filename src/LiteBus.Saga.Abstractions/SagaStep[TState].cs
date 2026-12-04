using System.Collections.Generic;
using LiteBus.Commands.Abstractions;

namespace LiteBus.Saga.Abstractions;

/// <summary>
///     One workflow step that invokes a participant command through the command mediator.
/// </summary>
/// <typeparam name="TState">The orchestrator state type the step reads and mutates in place.</typeparam>
/// <param name="Key">The stable step key recorded in <see cref="SagaStepRecord" /> checkpoints.</param>
/// <param name="RunAsync">The step body that sends the participant command and reports how the step ended.</param>
/// <param name="After">The keys of steps that must run before this step. The runner executes steps in an order that respects these edges.</param>
public sealed record SagaStep<TState>(
    string Key,
    Func<TState, ICommandMediator, CancellationToken, Task<StepOutcome>> RunAsync,
    IReadOnlyList<string> After);
