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
    /// <summary>
    ///     Cached invokers that close the generic load call over runtime saga state types.
    /// </summary>
    private static readonly ConcurrentDictionary<Type, Func<ISagaStore, SagaCorrelation, CancellationToken, Task<bool>>> Invokers = new();

    /// <summary>
    ///     Cached terminal-state invokers that close the generic load call over runtime saga state types.
    /// </summary>
    private static readonly ConcurrentDictionary<Type, Func<ISagaStore, SagaCorrelation, CancellationToken, Task<bool>>> TerminalInvokers = new();

    /// <summary>
    ///     Loads one saga instance and reports whether it completed.
    /// </summary>
    /// <param name="store">The durable saga store.</param>
    /// <param name="stateType">The saga state type that closes the generic store call.</param>
    /// <param name="correlation">The correlation that identifies the saga instance.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns><see langword="true" /> when a row exists and is completed; otherwise, <see langword="false" />.</returns>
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

    /// <summary>
    ///     Loads one saga instance and reports whether it ended terminally, completed or faulted.
    /// </summary>
    /// <param name="store">The durable saga store.</param>
    /// <param name="stateType">The saga state type that closes the generic store call.</param>
    /// <param name="correlation">The correlation that identifies the saga instance.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns><see langword="true" /> when a row exists and is completed or faulted; otherwise, <see langword="false" />.</returns>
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

    /// <summary>
    ///     Creates a cached completion invoker for one saga state type.
    /// </summary>
    /// <param name="stateType">The saga state type.</param>
    /// <returns>The completion invoker delegate.</returns>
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

    /// <summary>
    ///     Creates a cached terminal-state invoker for one saga state type.
    /// </summary>
    /// <param name="stateType">The saga state type.</param>
    /// <returns>The completion invoker delegate.</returns>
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
