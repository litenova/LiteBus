using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs before any command handler.
/// </summary>
/// <remarks>
///     Runs before the main handler for every command. Register several pre-handlers for logging, security
///     checks, or shared setup across all commands. Guards, validators, and shortcuts run before pre-handlers.
/// </remarks>
public interface ICommandPreHandler : IMessagePreHandler<ICommand>;
