using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     A command that produces <typeparamref name="TCommandResult" /> when handled.
/// </summary>
/// <typeparam name="TCommandResult">The result type the handler returns to the caller.</typeparam>
/// <remarks>
///     Extends <see cref="ICommand" />. Send the command through the generic send method on
///     <see cref="ICommandMediator" /> to receive the value the handler or an answering shortcut produced.
/// </remarks>
public interface ICommand<TCommandResult> : ICommand, IProducesResult<TCommandResult>;
