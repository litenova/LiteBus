using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Skips <typeparamref name="TCommand" /> without running its handler when the command was already applied.
/// </summary>
/// <typeparam name="TCommand">The command type this shortcut runs for.</typeparam>
/// <remarks>
///     Return <see cref="Shortcut.Answer" /> when running the handler again would change nothing. Mediation
///     reports <see cref="MediationOutcome.Answered" />. Denying the command is a different decision and belongs
///     to <see cref="ICommandGuard{TCommand}" />, which runs first. Use the result-typed shortcut for a command
///     that produces a result.
/// </remarks>
public interface ICommandShortcut<in TCommand> : IMessageShortcut<TCommand>
    where TCommand : ICommand;
