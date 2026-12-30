using System;
using System.Threading.Tasks;
using Autofac;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Runtime.Extensions.Autofac;

/// <summary>
///     Creates dispatch scopes through Autofac lifetime scopes.
/// </summary>
internal sealed class AutofacMessageDispatchScopeFactory : IMessageDispatchScopeFactory
{
    private readonly ILifetimeScope _rootScope;

    public AutofacMessageDispatchScopeFactory(ILifetimeScope rootScope)
    {
        ArgumentNullException.ThrowIfNull(rootScope);
        _rootScope = rootScope;
    }

    /// <inheritdoc />
    public IMessageDispatchScope CreateScope()
    {
        return new AutofacMessageDispatchScope(_rootScope.BeginLifetimeScope());
    }

    private sealed class AutofacMessageDispatchScope : IMessageDispatchScope
    {
        private readonly ILifetimeScope _scope;

        private readonly IServiceProvider _serviceProvider;

        public AutofacMessageDispatchScope(ILifetimeScope scope)
        {
            ArgumentNullException.ThrowIfNull(scope);
            _scope = scope;
            _serviceProvider = new AutofacServiceProviderAdapter(scope);
        }

        /// <inheritdoc />
        public IServiceProvider ServiceProvider => _serviceProvider;

        /// <inheritdoc />
        public void Dispose()
        {
            _scope.Dispose();
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            return _scope.DisposeAsync();
        }
    }
}
