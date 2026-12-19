using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Loads the context a command handler needs after the validation and pre-handler stages.
/// </summary>
/// <typeparam name="TCommand">The command type.</typeparam>
/// <typeparam name="TContext">The loaded context type.</typeparam>
public interface ICommandContextLoader<in TCommand, TContext> : IMessageContextLoader<TCommand, TContext>
    where TCommand : ICommand
{
}
