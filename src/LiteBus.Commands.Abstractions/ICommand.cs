namespace LiteBus.Commands.Abstractions;

/// <summary>
///     A request to change state, handled by exactly one registered handler and producing no result.
/// </summary>
/// <remarks>
///     Implement this marker on a command type. Send the command through <see cref="ICommandMediator" /> so the
///     pipeline runs guards, validators, shortcuts, pre-handlers, the handler, post-handlers, and completion
///     handlers. For a command that returns a value, use the generic command marker instead.
/// </remarks>
public interface ICommand;
