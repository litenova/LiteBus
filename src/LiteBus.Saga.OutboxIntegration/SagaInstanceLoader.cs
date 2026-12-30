using System;
using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga.OutboxIntegration;

/// <summary>
///     Loads saga completion state for runtime-resolved state types.
/// </summary>
/// <remarks>
///     <para>
///         The suppression hook resolves the state type from the saga definition at delivery time, after the
///         orchestrator slice registered it, so the generic store call is closed over the runtime type here instead
///         of duplicating the invoker the saga core keeps private.
///     </para>
/// </remarks>
internal static class SagaInstanceLoader
{
    private static readonly ConcurrentDictionary<Type, Func<ISagaStore, SagaCorrelation, CancellationToken, Task<bool>>> Invokers = new();

    private static readonly ConcurrentDictionary<Type, Func<ISagaStore, SagaCorrelation, CancellationToken, Task<bool>>> TerminalInvokers = new();

    internal static Task<bool> IsCompletedAsync(
        ISagaStore store,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
        Type stateType,
        SagaCorrelation correlation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(stateType);
        ArgumentNullException.ThrowIfNull(correlation);

        var invoker = Invokers.GetOrAdd(stateType, CreateIsCompletedInvoker);
        return invoker(store, correlation, cancellationToken);
    }

    internal static Task<bool> IsTerminalAsync(
        ISagaStore store,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
        Type stateType,
        SagaCorrelation correlation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(stateType);
        ArgumentNullException.ThrowIfNull(correlation);

        var invoker = TerminalInvokers.GetOrAdd(stateType, CreateIsTerminalInvoker);
        return invoker(store, correlation, cancellationToken);
    }

    private static Func<ISagaStore, SagaCorrelation, CancellationToken, Task<bool>> CreateIsCompletedInvoker(Type stateType)
    {
        var method = typeof(ISagaStore)
            .GetMethod(nameof(ISagaStore.LoadAsync), BindingFlags.Public | BindingFlags.Instance)!
            .MakeGenericMethod(stateType);

        var isCompletedProperty = typeof(SagaInstance<>)
            .MakeGenericType(stateType)
            .GetProperty(nameof(SagaInstance<object>.IsCompleted), BindingFlags.Public | BindingFlags.Instance)!;

        return async (store, correlation, cancellationToken) =>
        {
            var task = (Task) method.Invoke(store, [correlation, cancellationToken])!;
            await task.ConfigureAwait(false);

            var instance = task.GetType().GetProperty("Result")!.GetValue(task);
            return instance is not null && (bool) isCompletedProperty.GetValue(instance)!;
        };
    }

    private static Func<ISagaStore, SagaCorrelation, CancellationToken, Task<bool>> CreateIsTerminalInvoker(Type stateType)
    {
        var method = typeof(ISagaStore)
            .GetMethod(nameof(ISagaStore.LoadAsync), BindingFlags.Public | BindingFlags.Instance)!
            .MakeGenericMethod(stateType);

        var statusProperty = typeof(SagaInstance<>)
            .MakeGenericType(stateType)
            .GetProperty(nameof(SagaInstance<object>.Status), BindingFlags.Public | BindingFlags.Instance)!;

        return async (store, correlation, cancellationToken) =>
        {
            var task = (Task) method.Invoke(store, [correlation, cancellationToken])!;
            await task.ConfigureAwait(false);

            var instance = task.GetType().GetProperty("Result")!.GetValue(task);
            if (instance is null)
            {
                return false;
            }

            var status = (SagaStatus) statusProperty.GetValue(instance)!;
            return status is SagaStatus.Completed or SagaStatus.Faulted;
        };
    }
}
