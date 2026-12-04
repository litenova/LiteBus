namespace LiteBus.Saga.Abstractions;

/// <summary>
///     One persisted step checkpoint inside <see cref="SagaOrchestration{TState}" />.
/// </summary>
/// <param name="Key">The stable step key from <see cref="SagaStep{TState}.Key" />.</param>
/// <param name="Status">The persisted step progress. The runner skips steps already <see cref="SagaStepStatus.Completed" />.</param>
/// <param name="Reason">The held or failure reason from the last attempt, or <see langword="null" /> when the step has no recorded reason.</param>
/// <param name="CompletedAt">The UTC timestamp when the step last reached <see cref="SagaStepStatus.Completed" />, or <see langword="null" /> when it never completed.</param>
public sealed record SagaStepRecord(string Key, SagaStepStatus Status, string? Reason, DateTimeOffset? CompletedAt);
