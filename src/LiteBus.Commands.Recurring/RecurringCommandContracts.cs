using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Commands.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Resolves the command contract a recurring command implements and closes the mediator overload over it.
/// </summary>
/// <remarks>
///     The result type is only known at runtime, because a recurring command is registered by its own type rather
///     than by the pair of type and result. The closed delegate is cached per command type and result type, so the
///     reflection cost is paid once per registration rather than once per pass.
/// </remarks>
internal static class RecurringCommandContracts
{
    private static readonly ConcurrentDictionary<(Type CommandType, Type ResultType), Func<ICommandMediator, object, CommandMediationSettings?, CancellationToken, Task<object?>>> SendDelegates = new();

    private static readonly MethodInfo SendTypedAsyncMethod = typeof(RecurringCommandContracts)
                                                                  .GetMethod(nameof(SendTypedAsync), BindingFlags.NonPublic | BindingFlags.Static)
                                                              ?? throw new InvalidOperationException($"Could not resolve {nameof(SendTypedAsync)}.");

    internal static Type? FindResultContract(Type commandType)
    {
        ArgumentNullException.ThrowIfNull(commandType);

        var resultTypes = commandType
            .GetInterfaces()
            .Where(static contract => contract.IsGenericType && contract.GetGenericTypeDefinition() == typeof(ICommand<>))
            .Select(static contract => contract.GetGenericArguments()[0])
            .ToArray();

        if (resultTypes.Length > 1)
        {
            throw new LiteBusConfigurationException(
                $"The command type '{commandType.FullName}' implements more than one ICommand<> contract. "
                + "A recurring command must declare at most one result type.");
        }

        return resultTypes.SingleOrDefault();
    }

    internal static Task<object?> SendAsync(
        ICommandMediator mediator,
        object command,
        Type resultType,
        CommandMediationSettings? commandMediationSettings,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mediator);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(resultType);

        var send = SendDelegates.GetOrAdd(
            (command.GetType(), resultType),
            static key => CreateSendDelegate(key.ResultType));

        return send(mediator, command, commandMediationSettings, cancellationToken);
    }

    private static Func<ICommandMediator, object, CommandMediationSettings?, CancellationToken, Task<object?>> CreateSendDelegate(Type resultType)
    {
        ArgumentNullException.ThrowIfNull(resultType);

        return SendTypedAsyncMethod
            .MakeGenericMethod(resultType)
            .CreateDelegate<Func<ICommandMediator, object, CommandMediationSettings?, CancellationToken, Task<object?>>>();
    }

    private static async Task<object?> SendTypedAsync<TCommandResult>(
        ICommandMediator mediator,
        object command,
        CommandMediationSettings? commandMediationSettings,
        CancellationToken cancellationToken)
    {
        var result = await mediator
            .SendAsync((ICommand<TCommandResult>) command, commandMediationSettings, cancellationToken)
            .ConfigureAwait(false);

        return result;
    }
}
