using System;
using Autofac;

namespace LiteBus.Runtime.Extensions.Autofac;

/// <summary>
///     Adapts <see cref="IComponentContext" /> to <see cref="IServiceProvider" /> for LiteBus factory registrations.
/// </summary>
internal sealed class AutofacServiceProviderAdapter : IServiceProvider
{
    private readonly ILifetimeScope _lifetimeScope;

    public AutofacServiceProviderAdapter(ILifetimeScope lifetimeScope)
    {
        ArgumentNullException.ThrowIfNull(lifetimeScope);

        _lifetimeScope = lifetimeScope;
    }

    /// <summary>
    ///     Resolves a service instance from the Autofac component context.
    /// </summary>
    /// <param name="serviceType">The requested service type.</param>
    /// <returns>The resolved service instance, or <see langword="null" /> when Autofac cannot resolve the type.</returns>
    public object? GetService(Type serviceType)
    {
        return _lifetimeScope.ResolveOptional(serviceType);
    }
}
