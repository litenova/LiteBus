using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Handles <typeparamref name="TCommand" /> and returns <typeparamref name="TCommandResult" />.
/// </summary>
/// <typeparam name="TCommand">The command type this handler handles.</typeparam>
/// <typeparam name="TCommandResult">The result type this handler returns.</typeparam>
/// <remarks>
///     Register exactly one handler per command type. The handler runs business logic for the command and returns
///     the value the caller receives. Guards, validators, and shortcuts run before the handler; post-handlers and
///     completion handlers run after it.
/// </remarks>
public interface ICommandHandler<in TCommand, TCommandResult> : IAsyncMessageHandler<TCommand, TCommandResult> where TCommand : ICommand<TCommandResult>;
