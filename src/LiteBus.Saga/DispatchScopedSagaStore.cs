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
    private readonly IServiceProvider _rootProvider;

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

    private static async Task DisposeScopeAsync(IMessageDispatchScope? scope)
    {
        if (scope is not null)
        {
            await scope.DisposeAsync().ConfigureAwait(false);
        }
    }
}
