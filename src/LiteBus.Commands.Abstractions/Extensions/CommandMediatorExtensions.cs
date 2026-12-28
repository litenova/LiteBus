using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Sends commands through <see cref="ICommandMediator" /> with default settings or one routing tag.
/// </summary>
/// <remarks>
///     Each method forwards to the corresponding <see cref="ICommandMediator" /> send method. The tag overloads
///     build <see cref="CommandMediationSettings" /> with a single routing tag.
/// </remarks>
public static class CommandMediatorExtensions
{
    /// <summary>
    ///     Sends a command with default mediation settings.
    /// </summary>
    /// <param name="commandMediator">The mediator that sends the command.</param>
    /// <param name="command">The command to send.</param>
    /// <param name="cancellationToken">Cancels the send before the handler completes.</param>
    /// <returns>A task that completes when mediation finishes.</returns>
    /// <exception cref="System.ArgumentNullException">
    ///     <paramref name="commandMediator" /> or <paramref name="command" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">No registered handler matches <paramref name="command" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MultipleHandlerFoundException">More than one main handler matches <paramref name="command" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard or shortcut denied the command and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Send a command with default settings:
    ///     <code>
    ///         await commandMediator.SendAsync(new PlaceOrder(42), cancellationToken);
    ///     </code>
    /// </example>
    public static Task SendAsync(this ICommandMediator commandMediator,
                                 ICommand command,
                                 CancellationToken cancellationToken = default)
    {
        return commandMediator.SendAsync(command, null, cancellationToken);
    }

    /// <summary>
    ///     Sends a result-producing command with default mediation settings and returns its result.
    /// </summary>
    /// <typeparam name="TCommandResult">The result type produced by the command handler.</typeparam>
    /// <param name="commandMediator">The mediator that sends the command.</param>
    /// <param name="command">The command to send.</param>
    /// <param name="cancellationToken">Cancels the send before the handler completes.</param>
    /// <returns>A task containing the result produced by the handler.</returns>
    /// <exception cref="System.ArgumentNullException">
    ///     <paramref name="commandMediator" /> or <paramref name="command" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">No registered handler matches <paramref name="command" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MultipleHandlerFoundException">More than one main handler matches <paramref name="command" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard or shortcut denied the command and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Send a result-producing command with default settings and read its result:
    ///     <code>
    ///         Guid paymentId = await commandMediator.SendAsync(new ChargePayment(42), cancellationToken);
    ///     </code>
    /// </example>
    public static Task<TCommandResult> SendAsync<TCommandResult>(this ICommandMediator commandMediator,
                                                                 ICommand<TCommandResult> command,
                                                                 CancellationToken cancellationToken = default)
    {
        return commandMediator.SendAsync(command, null, cancellationToken);
    }

    /// <summary>
    ///     Sends a command limited to handlers carrying one routing tag.
    /// </summary>
    /// <param name="commandMediator">The mediator that sends the command.</param>
    /// <param name="command">The command to send.</param>
    /// <param name="tag">The single routing tag that limits mediation to handlers carrying the tag.</param>
    /// <param name="cancellationToken">Cancels the send before the handler completes.</param>
    /// <returns>A task that completes when mediation finishes.</returns>
    /// <exception cref="System.ArgumentNullException">
    ///     <paramref name="commandMediator" /> or <paramref name="command" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">No registered handler matches <paramref name="command" /> with <paramref name="tag" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MultipleHandlerFoundException">More than one main handler matches <paramref name="command" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard or shortcut denied the command and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Send a command limited to handlers carrying one routing tag:
    ///     <code>
    ///         await commandMediator.SendAsync(new PlaceOrder(42), "Orders", cancellationToken);
    ///     </code>
    /// </example>
    public static Task SendAsync(this ICommandMediator commandMediator,
                                 ICommand command,
                                 string tag,
                                 CancellationToken cancellationToken = default)
    {
        return commandMediator.SendAsync(command,
            new CommandMediationSettings
            {
                Routing = new CommandRoutingSettings
                {
                    Tags = [tag]
                }
            },
            cancellationToken);
    }

    /// <summary>
    ///     Sends a result-producing command limited to handlers carrying one routing tag and returns its result.
    /// </summary>
    /// <typeparam name="TCommandResult">The result type produced by the command handler.</typeparam>
    /// <param name="commandMediator">The mediator that sends the command.</param>
    /// <param name="command">The command to send.</param>
    /// <param name="tag">The single routing tag that limits mediation to handlers carrying the tag.</param>
    /// <param name="cancellationToken">Cancels the send before the handler completes.</param>
    /// <returns>A task containing the result produced by the handler.</returns>
    /// <exception cref="System.ArgumentNullException">
    ///     <paramref name="commandMediator" /> or <paramref name="command" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.NoHandlerFoundException">No registered handler matches <paramref name="command" /> with <paramref name="tag" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MultipleHandlerFoundException">More than one main handler matches <paramref name="command" />.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageDeniedException">A guard or shortcut denied the command and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="LiteBus.Messaging.Abstractions.MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <example>
    ///     Send a result-producing command with one routing tag and read its result:
    ///     <code>
    ///         Guid paymentId = await commandMediator.SendAsync(new ChargePayment(42), "Payments", cancellationToken);
    ///     </code>
    /// </example>
    public static Task<TCommandResult> SendAsync<TCommandResult>(this ICommandMediator commandMediator,
                                                                 ICommand<TCommandResult> command,
                                                                 string tag,
                                                                 CancellationToken cancellationToken = default)
    {
        return commandMediator.SendAsync(command,
            new CommandMediationSettings
            {
                Routing = new CommandRoutingSettings
                {
                    Tags = [tag]
                }
            },
            cancellationToken);
    }
}
