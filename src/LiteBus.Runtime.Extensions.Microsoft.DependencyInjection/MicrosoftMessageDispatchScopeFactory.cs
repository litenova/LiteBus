using System;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Runtime.Extensions.Microsoft.DependencyInjection;

/// <summary>
///     Creates dispatch scopes through Microsoft dependency injection.
/// </summary>
internal sealed class MicrosoftMessageDispatchScopeFactory : IMessageDispatchScopeFactory
{
    private readonly IServiceScopeFactory _scopeFactory;

    public MicrosoftMessageDispatchScopeFactory(IServiceScopeFactory scopeFactory)
    {
        ArgumentNullException.ThrowIfNull(scopeFactory);
        _scopeFactory = scopeFactory;
    }

    /// <inheritdoc />
    public IMessageDispatchScope CreateScope()
    {
        return new MicrosoftMessageDispatchScope(_scopeFactory.CreateScope());
    }

    private sealed class MicrosoftMessageDispatchScope : IMessageDispatchScope
    {
        private readonly IServiceScope _scope;

        public MicrosoftMessageDispatchScope(IServiceScope scope)
        {
            ArgumentNullException.ThrowIfNull(scope);
            _scope = scope;
        }

        /// <inheritdoc />
        public IServiceProvider ServiceProvider => _scope.ServiceProvider;

        /// <inheritdoc />
        public void Dispose()
        {
            _scope.Dispose();
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            if (_scope is IAsyncDisposable asyncDisposable)
            {
                return asyncDisposable.DisposeAsync();
            }

            _scope.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
