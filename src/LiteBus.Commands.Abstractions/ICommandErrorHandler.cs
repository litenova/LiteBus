using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs when command mediation faults and observes the failure.
/// </summary>
/// <remarks>
///     Runs when a pre-handler, the handler, or a post-handler faults. Register several handlers to log,
///     notify, or recover from faults across all commands. Use the typed error handlers to recover one command
///     with a fallback result.
/// </remarks>
public interface ICommandErrorHandler : IMessageErrorHandler<ICommand, object>;
