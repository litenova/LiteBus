using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Handles <typeparamref name="TCommand" /> without returning a result.
/// </summary>
/// <typeparam name="TCommand">The command type this handler handles.</typeparam>
/// <remarks>
///     Register exactly one handler per command type. The handler runs business logic and changes state without
///     returning a value. Guards, validators, and shortcuts run before the handler; post-handlers and completion
///     handlers run after it.
/// </remarks>
public interface ICommandHandler<in TCommand> : IAsyncMessageHandler<TCommand> where TCommand : ICommand;
