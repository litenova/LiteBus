using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs when mediation of <typeparamref name="TCommand" /> faults.
/// </summary>
/// <typeparam name="TCommand">The command type this error handler observes.</typeparam>
/// <typeparam name="TCommandResult">The result type produced by the command.</typeparam>
/// <remarks>
///     Set <see cref="MessageErrorContext{TCommand,TCommandResult}.Outcome" /> to
///     <see cref="MessageErrorOutcome.Handled" /> and set
///     <see cref="MessageErrorContext{TCommand,TCommandResult}.HandledResult" /> to suppress a recoverable fault
///     and return a fallback result to the caller.
/// </remarks>
public interface ICommandErrorHandler<TCommand, TCommandResult>
    : IMessageErrorHandler<TCommand, TCommandResult>
    where TCommand : ICommand<TCommandResult>;
