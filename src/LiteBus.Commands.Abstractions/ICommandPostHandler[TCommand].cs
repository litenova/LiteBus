using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs after <typeparamref name="TCommand" /> succeeds.
/// </summary>
/// <typeparam name="TCommand">The command type this post-handler runs for.</typeparam>
/// <remarks>
///     Runs after the main handler for the command succeeds. Register several post-handlers for logging or
///     notification scoped to this command type. It does not run on denial, invalid input, or failure.
/// </remarks>
public interface ICommandPostHandler<in TCommand> : IMessagePostHandler<TCommand, object> where TCommand : ICommand;
