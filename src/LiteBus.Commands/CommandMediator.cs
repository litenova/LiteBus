using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands.Abstractions;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.MediationStrategies;

namespace LiteBus.Commands;

/// <summary>
///     Sends commands to their registered handler through the mediation pipeline for immediate, in-process
///     handling.
/// </summary>
/// <example>
///     Send an order command through its registered handler:
///     <code><![CDATA[
///         await mediator.SendAsync(new PlaceOrderCommand(orderId, total));
///     ]]></code>
/// </example>
public sealed class CommandMediator : ICommandMediator
{
    private static readonly ConcurrentDictionary<Type, Func<CommandMediator, ICommand, CommandMediationSettings, CancellationToken, Task>> SendDispatchers = new();

    private static readonly ConcurrentDictionary<Type, Func<CommandMediator, ICommand, CommandMediationSettings, CancellationToken, Task<MediationResult>>> TrySendDispatchers = new();

    private static readonly MethodInfo SendResultBearingMethod = typeof(CommandMediator).GetMethod(nameof(SendResultBearingAsync), BindingFlags.NonPublic | BindingFlags.Static) ?? throw new InvalidOperationException($"Could not resolve {nameof(SendResultBearingAsync)}.");

    private static readonly MethodInfo TrySendResultBearingMethod = typeof(CommandMediator).GetMethod(nameof(TrySendResultBearingAsync), BindingFlags.NonPublic | BindingFlags.Static) ?? throw new InvalidOperationException($"Could not resolve {nameof(TrySendResultBearingAsync)}.");

    private readonly IMessageMediator _messageMediator;

    /// <summary>
    ///     Delegates command mediation to the core message mediator.
    /// </summary>
    /// <param name="messageMediator">The core message mediator that runs the command pipeline.</param>
    /// <exception cref="ArgumentNullException"><paramref name="messageMediator" /> is <see langword="null" />.</exception>
    public CommandMediator(IMessageMediator messageMediator)
    {
        ArgumentNullException.ThrowIfNull(messageMediator);

        _messageMediator = messageMediator;
    }

    /// <inheritdoc />
    public Task SendAsync(ICommand command, CommandMediationSettings? commandMediationSettings = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        commandMediationSettings ??= new CommandMediationSettings();

        var dispatcher = SendDispatchers.GetOrAdd(command.GetType(), CreateSendDispatcher);

        return dispatcher(this, command, commandMediationSettings, cancellationToken);
    }

    /// <inheritdoc />
    public Task<TCommandResult> SendAsync<TCommandResult>(ICommand<TCommandResult> command,
                                                          CommandMediationSettings? commandMediationSettings = null,
                                                          CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        commandMediationSettings ??= new CommandMediationSettings();
        var mediationStrategy = new SingleAsyncHandlerMediationStrategy<ICommand<TCommandResult>, TCommandResult>();
        var findStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy();

        var request = new MessageMediationRequest<ICommand<TCommandResult>, Task<TCommandResult>>
        {
            MessageResolveStrategy = findStrategy,
            MessageMediationStrategy = mediationStrategy,
            Tags = commandMediationSettings.Routing.Tags,
            Items = commandMediationSettings.Items,
            Identity = commandMediationSettings.Identity,
            Cause = commandMediationSettings.Cause,
            HandlerPredicate = commandMediationSettings.Routing.HandlerPredicate
        };

        return _messageMediator.Mediate(command, request, cancellationToken);
    }

    /// <inheritdoc />
    public Task<MediationResult> TrySendAsync(
        ICommand command,
        CommandMediationSettings? commandMediationSettings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        commandMediationSettings ??= new CommandMediationSettings();

        var dispatcher = TrySendDispatchers.GetOrAdd(command.GetType(), CreateTrySendDispatcher);

        return dispatcher(this, command, commandMediationSettings, cancellationToken);
    }

    /// <inheritdoc />
    public async Task<MediationResult<TCommandResult>> TrySendAsync<TCommandResult>(
        ICommand<TCommandResult> command,
        CommandMediationSettings? commandMediationSettings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        commandMediationSettings ??= new CommandMediationSettings();
        var capture = new MediationEndingCapture();

        var request = new MessageMediationRequest<ICommand<TCommandResult>, Task<TCommandResult>>
        {
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            MessageMediationStrategy = new SingleAsyncHandlerMediationStrategy<ICommand<TCommandResult>, TCommandResult>(),
            Tags = commandMediationSettings.Routing.Tags,
            Items = WithEndingCapture(commandMediationSettings.Items, capture),
            Identity = commandMediationSettings.Identity,
            Cause = commandMediationSettings.Cause,
            HandlerPredicate = commandMediationSettings.Routing.HandlerPredicate
        };

        try
        {
            var value = await _messageMediator.Mediate(command, request, cancellationToken).ConfigureAwait(false);

            // A registered refusal mapper returns a value rather than raising, so the outcome comes from the capture
            // and the mapped value comes back alongside it.
            return MediationResultFactory.FromCapture(capture, value, hasValue: true);
        }
        catch (Exception exception) when (MediationExceptionFilters.IsRefusal(exception))
        {
            EscapedRefusal.Record(capture, exception);
            return MediationResultFactory.FromCapture<TCommandResult>(capture, value: default, hasValue: false);
        }
    }

    /// <inheritdoc />
    public Task<MediationDecision> EvaluateAsync(
        ICommand command,
        CommandMediationSettings? commandMediationSettings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        commandMediationSettings ??= new CommandMediationSettings();

        var request = new MessageMediationRequest<ICommand, Task<MediationDecision>>
        {
            MessageMediationStrategy = new DecisionEvaluationMediationStrategy<ICommand>(),
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            Tags = commandMediationSettings.Routing.Tags,
            Items = commandMediationSettings.Items,
            Identity = commandMediationSettings.Identity,
            Cause = commandMediationSettings.Cause,
            HandlerPredicate = commandMediationSettings.Routing.HandlerPredicate
        };

        return _messageMediator.Mediate(command, request, cancellationToken);
    }

    private Task SendWithoutResultAsync(
        ICommand command,
        CommandMediationSettings commandMediationSettings,
        CancellationToken cancellationToken)
    {
        var mediationStrategy = new SingleAsyncHandlerMediationStrategy<ICommand>();
        var findStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy();

        var request = new MessageMediationRequest<ICommand, Task>
        {
            MessageMediationStrategy = mediationStrategy,
            MessageResolveStrategy = findStrategy,
            Tags = commandMediationSettings.Routing.Tags,
            Items = commandMediationSettings.Items,
            Identity = commandMediationSettings.Identity,
            Cause = commandMediationSettings.Cause,
            HandlerPredicate = commandMediationSettings.Routing.HandlerPredicate
        };

        return _messageMediator.Mediate(command, request, cancellationToken);
    }

    private static Task<TCommandResult> SendResultBearingAsync<TCommandResult>(
        CommandMediator mediator,
        ICommand command,
        CommandMediationSettings commandMediationSettings,
        CancellationToken cancellationToken)
    {
        return mediator.SendAsync((ICommand<TCommandResult>) command, commandMediationSettings, cancellationToken);
    }

    private async Task<MediationResult> TrySendWithoutResultAsync(
        ICommand command,
        CommandMediationSettings commandMediationSettings,
        CancellationToken cancellationToken)
    {
        var capture = new MediationEndingCapture();

        var request = new MessageMediationRequest<ICommand, Task>
        {
            MessageMediationStrategy = new SingleAsyncHandlerMediationStrategy<ICommand>(),
            MessageResolveStrategy = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy(),
            Tags = commandMediationSettings.Routing.Tags,
            Items = WithEndingCapture(commandMediationSettings.Items, capture),
            Identity = commandMediationSettings.Identity,
            Cause = commandMediationSettings.Cause,
            HandlerPredicate = commandMediationSettings.Routing.HandlerPredicate
        };

        try
        {
            await _messageMediator.Mediate(command, request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception exception) when (MediationExceptionFilters.IsRefusal(exception))
        {
            // A refusal is the ending this method exists to hand back as a value. Anything else propagates: a fault
            // is not something a boundary should branch on.
            EscapedRefusal.Record(capture, exception);
            return MediationResultFactory.FromCapture(capture);
        }

        return MediationResultFactory.FromCapture(capture);
    }

    private static async Task<MediationResult> TrySendResultBearingAsync<TCommandResult>(
        CommandMediator mediator,
        ICommand command,
        CommandMediationSettings commandMediationSettings,
        CancellationToken cancellationToken)
    {
        var typed = await mediator.TrySendAsync((ICommand<TCommandResult>) command, commandMediationSettings, cancellationToken).ConfigureAwait(false);

        return typed.Outcome switch
        {
            MediationOutcome.Denied => MediationResult.Denied(typed.Reason, typed.Code),
            MediationOutcome.Invalid => MediationResult.Invalid(typed.Reason, typed.Code, typed.Failures),
            MediationOutcome.Answered => MediationResult.Answered(typed.Reason, typed.Code),
            _ => MediationResult.Succeeded(),
        };
    }

    /// <summary>
    ///     Builds the non-generic send delegate for one command runtime type.
    /// </summary>
    /// <param name="commandType">The command runtime type the delegate is built for.</param>
    /// <returns>The delegate that sends commands of that type.</returns>
    /// <remarks>
    ///     A command whose runtime type implements several <see cref="ICommand{TCommandResult}" /> contracts keeps
    ///     the no-result path: there is no single result type to close the generic overload over, so the pipeline
    ///     runs without a result rather than guessing which contract the caller meant.
    /// </remarks>
    private static Func<CommandMediator, ICommand, CommandMediationSettings, CancellationToken, Task> CreateSendDispatcher(Type commandType)
    {
        var resultType = FindSingleResultType(commandType);

        if (resultType is null)
        {
            return static (mediator, command, settings, cancellationToken) => mediator.SendWithoutResultAsync(command, settings, cancellationToken);
        }

        return SendResultBearingMethod.MakeGenericMethod(resultType).CreateDelegate<Func<CommandMediator, ICommand, CommandMediationSettings, CancellationToken, Task>>();
    }

    /// <summary>
    ///     Builds the non-generic try-send delegate for one command runtime type.
    /// </summary>
    /// <param name="commandType">The command runtime type the delegate is built for.</param>
    /// <returns>The delegate that sends commands of that type and reports how the mediation ended.</returns>
    /// <remarks>
    ///     A command whose runtime type implements several <see cref="ICommand{TCommandResult}" /> contracts keeps
    ///     the no-result path: there is no single result type to close the generic overload over, so the pipeline
    ///     runs without a result rather than guessing which contract the caller meant.
    /// </remarks>
    private static Func<CommandMediator, ICommand, CommandMediationSettings, CancellationToken, Task<MediationResult>> CreateTrySendDispatcher(Type commandType)
    {
        var resultType = FindSingleResultType(commandType);

        if (resultType is null)
        {
            return static (mediator, command, settings, cancellationToken) => mediator.TrySendWithoutResultAsync(command, settings, cancellationToken);
        }

        return TrySendResultBearingMethod.MakeGenericMethod(resultType).CreateDelegate<Func<CommandMediator, ICommand, CommandMediationSettings, CancellationToken, Task<MediationResult>>>();
    }

    private static Type? FindSingleResultType(Type commandType)
    {
        Type? resultType = null;

        foreach (var contract in commandType.GetInterfaces())
        {
            if (!contract.IsGenericType || contract.GetGenericTypeDefinition() != typeof(ICommand<>))
            {
                continue;
            }

            if (resultType is not null)
            {
                return null;
            }

            resultType = contract.GetGenericArguments()[0];
        }

        return resultType;
    }

    /// <summary>
    ///     Copies the caller's items and adds the ending capture the strategy fills in.
    /// </summary>
    /// <param name="items">The items the caller supplied.</param>
    /// <param name="capture">The capture to install.</param>
    /// <returns>The items to pass to the mediator.</returns>
    /// <remarks>
    ///     Copied rather than mutated, because the settings object may be reused across calls and installing a capture
    ///     into it would leave one mediation writing into a previous call's result.
    /// </remarks>
    private static Dictionary<string, object> WithEndingCapture(
        IDictionary<string, object> items,
        MediationEndingCapture capture)
    {
        return new Dictionary<string, object>(items, StringComparer.Ordinal)
        {
            [MediationEndingCapture.ItemKey] = capture
        };
    }
}
