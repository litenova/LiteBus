using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Validates and parses a command into a strongly-typed representation during the Validation pre-stage.
/// </summary>
/// <typeparam name="TCommand">The command type.</typeparam>
/// <typeparam name="TParsed">The parsed command payload type.</typeparam>
public interface ICommandParser<in TCommand, TParsed> : IMessageParser<TCommand, TParsed>
    where TCommand : ICommand
{
}
