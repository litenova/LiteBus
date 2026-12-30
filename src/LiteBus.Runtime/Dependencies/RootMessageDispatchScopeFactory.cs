using System;
using System.Threading.Tasks;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Runtime.Dependencies;

/// <summary>
///     Creates dispatch scopes that resolve dependencies from an explicitly supplied root provider.
/// </summary>
/// <remarks>
///     Use this factory only when dispatch may resolve scoped services from the root provider.
///     Container adapters register a scoped factory instead.
/// </remarks>
public sealed class RootMessageDispatchScopeFactory : IMessageDispatchScopeFactory
{
    private readonly IServiceProvider _rootServiceProvider;

    /// <summary>
    ///     Creates a factory that returns scopes backed by <paramref name="rootServiceProvider" />.
    /// </summary>
    /// <param name="rootServiceProvider">The root provider used for every dispatch.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="rootServiceProvider" /> is <see langword="null" />.
    /// </exception>
    public RootMessageDispatchScopeFactory(IServiceProvider rootServiceProvider)
    {
        ArgumentNullException.ThrowIfNull(rootServiceProvider);
        _rootServiceProvider = rootServiceProvider;
    }

    /// <inheritdoc />
    public IMessageDispatchScope CreateScope()
    {
        return new RootMessageDispatchScope(_rootServiceProvider);
    }

    /// <summary>
    ///     Exposes the root provider without taking ownership of it.
    /// </summary>
    private sealed class RootMessageDispatchScope : IMessageDispatchScope
    {
        private readonly IServiceProvider _serviceProvider;

        /// <summary>
        ///     Creates a scope that exposes <paramref name="serviceProvider" /> without owning it.
        /// </summary>
        /// <param name="serviceProvider">The provider exposed by this scope.</param>
        /// <exception cref="ArgumentNullException">
        ///     <paramref name="serviceProvider" /> is <see langword="null" />.
        /// </exception>
        public RootMessageDispatchScope(IServiceProvider serviceProvider)
        {
            ArgumentNullException.ThrowIfNull(serviceProvider);
            _serviceProvider = serviceProvider;
        }

        /// <inheritdoc />
        public IServiceProvider ServiceProvider => _serviceProvider;

        /// <inheritdoc />
        public void Dispose()
        {
        }

        /// <inheritdoc />
        public ValueTask DisposeAsync()
        {
            return ValueTask.CompletedTask;
        }
    }
}
