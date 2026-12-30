using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs when mediation of <typeparamref name="TCommand" /> faults.
/// </summary>
/// <typeparam name="TCommand">The command type this error handler observes.</typeparam>
/// <remarks>
///     Runs when mediation of the command faults. Use it for recovery or reporting scoped to this command type.
///     Use the result-typed error handler when recovery returns a fallback value.
/// </remarks>
public interface ICommandErrorHandler<TCommand> : IMessageErrorHandler<TCommand, object> where TCommand : ICommand;
