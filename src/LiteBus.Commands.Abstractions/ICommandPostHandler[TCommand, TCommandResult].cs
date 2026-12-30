using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Runs after <typeparamref name="TCommand" /> succeeds, with the typed result.
/// </summary>
/// <typeparam name="TCommand">The command type this post-handler runs for.</typeparam>
/// <typeparam name="TCommandResult">The result type produced by the command.</typeparam>
/// <remarks>
///     Runs after the handler produces <typeparamref name="TCommandResult" />. The handler receives the command
///     and its result for logging, caching, or follow-up work that depends on the outcome. It does not run on
///     denial, invalid input, or failure.
/// </remarks>
public interface ICommandPostHandler<in TCommand, in TCommandResult> : IMessagePostHandler<TCommand, TCommandResult>
    where TCommand : ICommand<TCommandResult>
    where TCommandResult : notnull;
