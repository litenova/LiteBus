using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Abstractions;

/// <summary>
///     Sends commands to their registered handlers and runs the command mediation pipeline.
/// </summary>
/// <remarks>
///     <para>
///         For each command, the pipeline runs guards, validators, shortcuts, pre-handlers, context loaders, the
///         main handler, post-handlers, error handlers on unhandled faults, and completion handlers. A command
///         without a result uses <c>SendAsync(ICommand)</c>; use the generic overload when the handler returns a
///         value.
///     </para>
///     <para>
///         The <c>SendAsync</c> methods throw on denial and validation failure. Use the <c>TrySendAsync</c>
///         methods when the caller branches on the outcome instead of catching exceptions. Faults throw from
///         every method.
///     </para>
/// </remarks>
/// <example>
///     Send a command that produces no result, then a command that returns the payment id:
///     <code>
///         await commandMediator.SendAsync(new PlaceOrder(42), cancellationToken: cancellationToken);
///         Guid paymentId = await commandMediator.SendAsync(new ChargePayment(42), cancellationToken: cancellationToken);
///     </code>
/// </example>
public interface ICommandMediator
{
    /// <summary>
    ///     Sends a command that produces no result through its registered handler.
    /// </summary>
    /// <param name="command">The command to send.</param>
    /// <param name="commandMediationSettings">Optional routing, pipeline items, identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>A task that completes when the mediation pipeline finishes.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="command" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="command" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the command and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <remarks>
    ///     The pipeline runs guards, validators, shortcuts, pre-handlers, context loaders, the handler,
    ///     post-handlers, and completion handlers. Error handlers run when the pipeline faults. A shortcut answer
    ///     completes without running the handler.
    /// </remarks>
    Task SendAsync(ICommand command, CommandMediationSettings? commandMediationSettings = null, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Sends a result-producing command through its registered handler and returns the result.
    /// </summary>
    /// <typeparam name="TCommandResult">The result type produced by the command handler.</typeparam>
    /// <param name="command">The command to send.</param>
    /// <param name="commandMediationSettings">Optional routing, pipeline items, identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>A task containing the result produced by the handler or an answering shortcut.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="command" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="command" />.</exception>
    /// <exception cref="LiteBusMessageDeniedException">A guard or shortcut denied the command and no refusal mapper applied.</exception>
    /// <exception cref="LiteBusMessageInvalidException">A validator reported failures and no refusal mapper applied.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <remarks>
    ///     The pipeline runs guards, validators, shortcuts, pre-handlers, context loaders, the handler,
    ///     post-handlers, and completion handlers. Error handlers run when the pipeline faults. The returned value
    ///     comes from the handler or from an answering shortcut.
    /// </remarks>
    Task<TCommandResult> SendAsync<TCommandResult>(ICommand<TCommandResult> command,
                                                   CommandMediationSettings? commandMediationSettings = null,
                                                   CancellationToken cancellationToken = default);

    /// <summary>
    ///     Sends a command and returns how the mediation ended instead of throwing on a refusal.
    /// </summary>
    /// <param name="command">The command to send.</param>
    /// <param name="commandMediationSettings">Optional routing, pipeline items, identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>The mediation outcome, with the refusal reason and code when a guard or validator stopped the pipeline.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="command" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="command" />.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <remarks>
    ///     Denial and validation failure return as values in the <see cref="MediationResult" />. The corresponding
    ///     <c>SendAsync</c> method throws <see cref="LiteBusMessageDeniedException" /> or
    ///     <see cref="LiteBusMessageInvalidException" /> for the same endings. A fault still throws.
    /// </remarks>
    Task<MediationResult> TrySendAsync(
        ICommand command,
        CommandMediationSettings? commandMediationSettings = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Sends a result-producing command and returns how the mediation ended, with the value on success.
    /// </summary>
    /// <typeparam name="TCommandResult">The result type produced by the command handler.</typeparam>
    /// <param name="command">The command to send.</param>
    /// <param name="commandMediationSettings">Optional routing, pipeline items, identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels mediation before the handler completes.</param>
    /// <returns>The mediation outcome with the produced value on success, or the refusal details when refused.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command" /> is <see langword="null" />.</exception>
    /// <exception cref="NoHandlerFoundException">No registered handler matches <paramref name="command" />.</exception>
    /// <exception cref="MultipleHandlerFoundException">More than one main handler matches <paramref name="command" />.</exception>
    /// <exception cref="MessageFaultException">A required port or configuration dependency was missing during mediation.</exception>
    /// <remarks>
    ///     Read <see cref="MediationResult{TCommandResult}.IsSuccess" /> before the value: a refusal produces none,
    ///     unless a refusal mapper is registered, in which case the mapped value arrives alongside the denied
    ///     outcome. A fault still throws.
    /// </remarks>
    Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(
        ICommand<TCommandResult> command,
        CommandMediationSettings? commandMediationSettings = null,
        CancellationToken cancellationToken = default);

    /// <summary>
    ///     Evaluates the guard and validator stages for a command without performing it.
    /// </summary>
    /// <param name="command">The command to evaluate.</param>
    /// <param name="commandMediationSettings">Optional routing, pipeline items, identity, and cause settings.</param>
    /// <param name="cancellationToken">Cancels evaluation before all decision stages complete.</param>
    /// <returns>The <see cref="MediationDecision" /> reached by the guard and validator stages.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="command" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Only guards and validators run. Shortcuts, pre-handlers, context loaders, the handler, post-handlers,
    ///     completion handlers, and audit capture do not run, so idempotency keys and holds are never claimed.
    ///     Guards must be free of effects a caller would not want from a permission check; loading an aggregate to
    ///     decide is permitted and repeats on every evaluation.
    /// </remarks>
    Task<MediationDecision> EvaluateAsync(
        ICommand command,
        CommandMediationSettings? commandMediationSettings = null,
        CancellationToken cancellationToken = default);
}
