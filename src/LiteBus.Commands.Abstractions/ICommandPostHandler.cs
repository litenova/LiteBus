using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs after any command handler completes successfully.
/// </summary>
/// <remarks>
///     Runs after the main handler succeeds. Register several post-handlers for logging, notification, or cleanup
///     across all commands. Post-handlers do not run on denial, invalid input, or failure.
/// </remarks>
public interface ICommandPostHandler : IMessagePostHandler<ICommand, object>;
