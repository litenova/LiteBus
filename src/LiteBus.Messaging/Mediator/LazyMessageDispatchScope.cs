using System;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Messaging.Mediator;

/// <summary>
///     Defers creation of a dispatch dependency scope until a handler is resolved.
/// </summary>
/// <remarks>
///     Stream mediation can return an asynchronous enumerable that the caller never enumerates. Deferring the host scope
///     keeps that abandoned result from retaining container-scoped services.
/// </remarks>
internal sealed class LazyMessageDispatchScope : IMessageDispatchScope
{
    private readonly IMessageDispatchScopeFactory _scopeFactory;

    private readonly object _gate = new();

    private readonly IServiceProvider _deferredServiceProvider;

    private IMessageDispatchScope? _scope;

    private bool _disposed;

    public LazyMessageDispatchScope(IMessageDispatchScopeFactory scopeFactory)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        _scopeFactory = scopeFactory;
        _deferredServiceProvider = new DeferredServiceProvider(this);
    }

    /// <inheritdoc />
    public IServiceProvider ServiceProvider => _deferredServiceProvider;

    private IServiceProvider GetScopeProvider()
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return (_scope ??= _scopeFactory.CreateScope()).ServiceProvider;
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        IMessageDispatchScope? scope;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            scope = _scope;
            _scope = null;
        }

        scope?.Dispose();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        IMessageDispatchScope? scope;

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            scope = _scope;
            _scope = null;
        }

        if (scope is not null)
        {
            await scope.DisposeAsync().ConfigureAwait(false);
        }
    }

    private sealed class DeferredServiceProvider : IServiceProvider
    {
        private readonly LazyMessageDispatchScope _owner;

        public DeferredServiceProvider(LazyMessageDispatchScope owner)
        {
            _owner = owner;
        }

        /// <inheritdoc />
        public object? GetService(Type serviceType)
        {
            ArgumentNullException.ThrowIfNull(serviceType);
            return _owner.GetScopeProvider().GetService(serviceType);
        }
    }
}
