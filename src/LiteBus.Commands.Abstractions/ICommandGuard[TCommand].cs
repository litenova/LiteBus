using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Decides before handlers run whether <typeparamref name="TCommand" /> may proceed.
/// </summary>
/// <typeparam name="TCommand">The command type this guard runs for.</typeparam>
/// <remarks>
///     Return <see cref="Verdict.Allow" /> to let the command proceed, or <see cref="Verdict.Deny" /> to stop the
///     pipeline. Denial reports <see cref="MediationOutcome.Denied" /> and never owes the caller the value the
///     handler would have produced, so this guard fits result-producing commands as well. Skipping a command that
///     was already applied is an answer, not a denial, and belongs to
///     <see cref="ICommandShortcut{TCommand}" />, which runs after guards.
/// </remarks>
public interface ICommandGuard<in TCommand> : IMessageGuard<TCommand>
    where TCommand : ICommand;
