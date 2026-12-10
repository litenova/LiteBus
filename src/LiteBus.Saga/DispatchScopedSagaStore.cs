using System.Collections.Generic;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;
using LiteBus.Saga.Abstractions;

namespace LiteBus.Saga;

/// <summary>
///     Resolves the saga store from a fresh dispatch scope for every operation, so a singleton hook never captures a
///     scoped store.
/// </summary>
/// <remarks>
///     <para>
///         Ambient-transaction saga stores are scoped: the scoped instance joins the transaction its scope opened,
///         and a singleton capturing it would either fail scope validation or keep using one scope's transaction
///         forever. Processor hooks are singletons resolved once from the root provider, so they receive this proxy
///         instead of the store itself. Each operation opens a dispatch scope, resolves the store from it, delegates,
///         and disposes the scope. Without an ambient transaction in the new scope the store falls back to its
///         immediate-commit path, which is the same behavior the singleton store had.
///     </para>
///     <para>
///         Application code that opens its own unit of work resolves <see cref="ISagaStore" /> directly from that
///         scope and joins its transaction; only the framework hooks go through this proxy.
///     </para>
/// </remarks>
internal sealed class DispatchScopedSagaStore : ISagaStore
{
    /// <summary>
    ///     The root provider the singleton hook was constructed from, used to find the dispatch scope factory and, when
    ///     no factory is registered, to resolve the store directly.
    /// </summary>
    private readonly IServiceProvider _rootProvider;

    /// <summary>
    ///     Initializes a new instance of the <see cref="DispatchScopedSagaStore" /> class.
    /// </summary>
    /// <param name="rootProvider">The root provider used to resolve dispatch scopes and, without one, the store itself.</param>
    internal DispatchScopedSagaStore(IServiceProvider rootProvider)
    {
        ArgumentNullException.ThrowIfNull(rootProvider);
        _rootProvider = rootProvider;
    }

    /// <inheritdoc />
    public async Task<SagaInstance<TState>?> LoadAsync<TState>(
        SagaCorrelation correlation,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        var (store, scope) = ResolveStore();
        try
        {
            return await store.LoadAsync<TState>(correlation, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DisposeScopeAsync(scope).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task SaveAsync<TState>(
        SagaSaveItem<TState> item,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        var (store, scope) = ResolveStore();
        try
        {
            await store.SaveAsync(item, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DisposeScopeAsync(scope).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task SaveAndCompleteAsync<TState>(
        SagaSaveItem<TState> item,
        CancellationToken cancellationToken = default)
        where TState : class, new()
    {
        var (store, scope) = ResolveStore();
        try
        {
            await store.SaveAndCompleteAsync(item, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DisposeScopeAsync(scope).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task CompleteAsync(SagaCompleteItem item, CancellationToken cancellationToken = default)
    {
        var (store, scope) = ResolveStore();
        try
        {
            await store.CompleteAsync(item, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DisposeScopeAsync(scope).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<SagaInstanceSummary>> QueryAsync(
        SagaQueryFilter filter,
        CancellationToken cancellationToken = default)
    {
        var (store, scope) = ResolveStore();
        try
        {
            return await store.QueryAsync(filter, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DisposeScopeAsync(scope).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async Task<int> PurgeAsync(SagaPurgeFilter filter, CancellationToken cancellationToken = default)
    {
        var (store, scope) = ResolveStore();
        try
        {
            return await store.PurgeAsync(filter, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await DisposeScopeAsync(scope).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Resolves the store for one operation, opening a dispatch scope when a scope factory is registered.
    /// </summary>
    /// <returns>The resolved store and the scope to dispose after the operation, or <see langword="null" /> for the root provider.</returns>
    /// <exception cref="LiteBusDependencyResolutionException">Thrown when no saga store is registered.</exception>
    private (ISagaStore Store, IMessageDispatchScope? Scope) ResolveStore()
    {
        if (_rootProvider.GetService(typeof(IMessageDispatchScopeFactory)) is IMessageDispatchScopeFactory factory)
        {
            var scope = factory.CreateScope();
            var store = scope.ServiceProvider.GetService(typeof(ISagaStore)) as ISagaStore;

            if (store is null)
            {
                scope.Dispose();
                throw new LiteBusDependencyResolutionException(typeof(ISagaStore));
            }

            return (store, scope);
        }

        var rootStore = _rootProvider.GetService(typeof(ISagaStore)) as ISagaStore
            ?? throw new LiteBusDependencyResolutionException(typeof(ISagaStore));

        return (rootStore, null);
    }

    /// <summary>
    ///     Disposes one dispatch scope opened for a store operation.
    /// </summary>
    /// <param name="scope">The scope to dispose, or <see langword="null" /> when the root provider resolved the store.</param>
    /// <returns>A task that completes when the scope is disposed.</returns>
    private static async Task DisposeScopeAsync(IMessageDispatchScope? scope)
    {
        if (scope is not null)
        {
            await scope.DisposeAsync().ConfigureAwait(false);
        }
    }
}
