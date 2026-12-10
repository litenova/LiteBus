using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga;

/// <summary>
///     Invokes generic <see cref="ISagaStore" /> methods for runtime-resolved state types.
/// </summary>
internal static class SagaStoreInvoker
{
    /// <summary>
    ///     Cached generic invokers keyed by state type and operation.
    /// </summary>
    private static readonly ConcurrentDictionary<(Type StateType, string Operation), object> InvokerCache = new();

    /// <summary>
    ///     Loads saga state for a runtime-resolved state type.
    /// </summary>
    /// <param name="store">The saga store.</param>
    /// <param name="stateType">The saga state type.</param>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>
    ///     The loaded state, version, completion flag, lifecycle state, status reason, and applied message
    ///     identifier when a row exists.
    /// </returns>
    internal static async Task<(object State, int Version, bool IsCompleted, SagaStatus Status, string? StatusReason, Guid? LastAppliedMessageId)?> LoadAsync(
        ISagaStore store,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
        Type stateType,
        SagaCorrelation correlation,
        CancellationToken cancellationToken)
    {
        var invoker = (LoadInvoker) InvokerCache.GetOrAdd(
            (stateType, nameof(ISagaStore.LoadAsync)),
            _ => CreateLoadInvoker(stateType));

        return await invoker(store, correlation, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    ///     Saves saga state for a runtime-resolved state type.
    /// </summary>
    /// <param name="store">The saga store.</param>
    /// <param name="stateType">The saga state type.</param>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="state">The state object.</param>
    /// <param name="expectedVersion">The optimistic lock version.</param>
    /// <param name="appliedMessageId">The durable inbox message identifier applied by this save.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <param name="status">The lifecycle state persisted with the saga row.</param>
    /// <param name="statusReason">The status reason persisted with the saga row.</param>
    /// <returns>A task that completes when the save succeeds.</returns>
    internal static Task SaveAsync(
        ISagaStore store,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
        Type stateType,
        SagaCorrelation correlation,
        object state,
        int expectedVersion,
        Guid? appliedMessageId,
        CancellationToken cancellationToken,
        SagaStatus status = SagaStatus.Running,
        string? statusReason = null)
    {
        var invoker = (SaveInvoker) InvokerCache.GetOrAdd(
            (stateType, nameof(ISagaStore.SaveAsync)),
            _ => CreateSaveInvoker(stateType));

        return invoker(store, correlation, state, expectedVersion, appliedMessageId, status, statusReason, cancellationToken);
    }

    /// <summary>
    ///     Writes the final saga state and marks the instance completed for a runtime-resolved state type.
    /// </summary>
    /// <param name="store">The saga store.</param>
    /// <param name="stateType">The saga state type.</param>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="state">The final state object.</param>
    /// <param name="expectedVersion">The optimistic lock version.</param>
    /// <param name="appliedMessageId">The durable inbox message identifier applied by this write.</param>
    /// <param name="statusReason">The caller-supplied reason the stores ignore: completion clears the stored reason.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the atomic save and completion succeeds.</returns>
    internal static Task SaveAndCompleteAsync(
        ISagaStore store,
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)]
        Type stateType,
        SagaCorrelation correlation,
        object state,
        int expectedVersion,
        Guid? appliedMessageId,
        string? statusReason,
        CancellationToken cancellationToken)
    {
        var invoker = (SaveAndCompleteInvoker) InvokerCache.GetOrAdd(
            (stateType, nameof(ISagaStore.SaveAndCompleteAsync)),
            _ => CreateSaveAndCompleteInvoker(stateType));

        return invoker(store, correlation, state, expectedVersion, appliedMessageId, statusReason, cancellationToken);
    }

    /// <summary>
    ///     Creates a cached load invoker for one state type.
    /// </summary>
    /// <param name="stateType">The saga state type.</param>
    /// <returns>The load invoker delegate.</returns>
    private static LoadInvoker CreateLoadInvoker(Type stateType)
    {
        var method = typeof(ISagaStore)
            .GetMethod(nameof(ISagaStore.LoadAsync), BindingFlags.Public | BindingFlags.Instance)!
            .MakeGenericMethod(stateType);

        return async (store, correlation, cancellationToken) =>
        {
            var task = (Task) method.Invoke(store, [correlation, cancellationToken])!;
            await task.ConfigureAwait(false);

            var result = task.GetType().GetProperty("Result")?.GetValue(task);

            if (result is null)
            {
                return null;
            }

            var stateProperty = result.GetType().GetProperty(nameof(SagaInstance<object>.State));
            var versionProperty = result.GetType().GetProperty(nameof(SagaInstance<object>.Version));
            var completedProperty = result.GetType().GetProperty(nameof(SagaInstance<object>.IsCompleted));
            var statusProperty = result.GetType().GetProperty(nameof(SagaInstance<object>.Status));
            var statusReasonProperty = result.GetType().GetProperty(nameof(SagaInstance<object>.StatusReason));
            var appliedMessageProperty = result.GetType().GetProperty(nameof(SagaInstance<object>.LastAppliedMessageId));

            return (
                stateProperty!.GetValue(result)!,
                (int) versionProperty!.GetValue(result)!,
                (bool) completedProperty!.GetValue(result)!,
                (SagaStatus) statusProperty!.GetValue(result)!,
                (string?) statusReasonProperty?.GetValue(result),
                (Guid?) appliedMessageProperty?.GetValue(result));
        };
    }

    /// <summary>
    ///     Creates a cached save invoker for one state type.
    /// </summary>
    /// <param name="stateType">The saga state type.</param>
    /// <returns>The save invoker delegate.</returns>
    private static SaveInvoker CreateSaveInvoker(Type stateType)
    {
        var method = typeof(ISagaStore)
            .GetMethod(nameof(ISagaStore.SaveAsync), BindingFlags.Public | BindingFlags.Instance)!
            .MakeGenericMethod(stateType);

        var itemType = typeof(SagaSaveItem<>).MakeGenericType(stateType);

        return (store, correlation, state, expectedVersion, appliedMessageId, status, statusReason, cancellationToken) =>
        {
            var item = Activator.CreateInstance(itemType, correlation, state, expectedVersion)!;
            itemType.GetProperty(nameof(SagaSaveItem<object>.AppliedMessageId))?.SetValue(item, appliedMessageId);
            itemType.GetProperty(nameof(SagaSaveItem<object>.Status))?.SetValue(item, status);
            itemType.GetProperty(nameof(SagaSaveItem<object>.StatusReason))?.SetValue(item, statusReason);
            return (Task) method.Invoke(store, [item, cancellationToken])!;
        };
    }

    /// <summary>
    ///     Creates a cached save-and-complete invoker for one state type.
    /// </summary>
    /// <param name="stateType">The saga state type.</param>
    /// <returns>The save-and-complete invoker delegate.</returns>
    private static SaveAndCompleteInvoker CreateSaveAndCompleteInvoker(Type stateType)
    {
        var method = typeof(ISagaStore)
            .GetMethod(nameof(ISagaStore.SaveAndCompleteAsync), BindingFlags.Public | BindingFlags.Instance)!
            .MakeGenericMethod(stateType);

        var itemType = typeof(SagaSaveItem<>).MakeGenericType(stateType);

        return (store, correlation, state, expectedVersion, appliedMessageId, statusReason, cancellationToken) =>
        {
            var item = Activator.CreateInstance(itemType, correlation, state, expectedVersion)!;
            itemType.GetProperty(nameof(SagaSaveItem<object>.AppliedMessageId))?.SetValue(item, appliedMessageId);
            itemType.GetProperty(nameof(SagaSaveItem<object>.StatusReason))?.SetValue(item, statusReason);
            return (Task) method.Invoke(store, [item, cancellationToken])!;
        };
    }

    /// <summary>
    ///     Delegate that loads saga state for one runtime-resolved state type.
    /// </summary>
    /// <param name="store">The saga store.</param>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>The loaded state tuple when a row exists.</returns>
    private delegate Task<(object State, int Version, bool IsCompleted, SagaStatus Status, string? StatusReason, Guid? LastAppliedMessageId)?> LoadInvoker(
        ISagaStore store,
        SagaCorrelation correlation,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Delegate that saves saga state for one runtime-resolved state type.
    /// </summary>
    /// <param name="store">The saga store.</param>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="state">The state object.</param>
    /// <param name="expectedVersion">The optimistic lock version.</param>
    /// <param name="appliedMessageId">The durable inbox message identifier applied by this save.</param>
    /// <param name="status">The lifecycle state persisted with the saga row.</param>
    /// <param name="statusReason">The status reason persisted with the saga row.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the save succeeds.</returns>
    private delegate Task SaveInvoker(
        ISagaStore store,
        SagaCorrelation correlation,
        object state,
        int expectedVersion,
        Guid? appliedMessageId,
        SagaStatus status,
        string? statusReason,
        CancellationToken cancellationToken);

    /// <summary>
    ///     Delegate that writes the final saga state and marks the instance completed for one runtime-resolved state
    ///     type.
    /// </summary>
    /// <param name="store">The saga store.</param>
    /// <param name="correlation">The saga correlation.</param>
    /// <param name="state">The final state object.</param>
    /// <param name="expectedVersion">The optimistic lock version.</param>
    /// <param name="appliedMessageId">The durable inbox message identifier applied by this write.</param>
    /// <param name="statusReason">The status reason persisted with the completed saga row.</param>
    /// <param name="cancellationToken">A token that cancels the operation.</param>
    /// <returns>A task that completes when the atomic save and completion succeeds.</returns>
    private delegate Task SaveAndCompleteInvoker(
        ISagaStore store,
        SagaCorrelation correlation,
        object state,
        int expectedVersion,
        Guid? appliedMessageId,
        string? statusReason,
        CancellationToken cancellationToken);
}
