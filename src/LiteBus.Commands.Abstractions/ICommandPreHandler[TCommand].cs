using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs before the handler for <typeparamref name="TCommand" />.
/// </summary>
/// <typeparam name="TCommand">The command type this pre-handler runs for.</typeparam>
/// <remarks>
///     Register several pre-handlers for setup scoped to this command type. Guards, validators, and shortcuts
///     run before pre-handlers.
/// </remarks>
public interface ICommandPreHandler<in TCommand> : IMessagePreHandler<TCommand> where TCommand : ICommand;
