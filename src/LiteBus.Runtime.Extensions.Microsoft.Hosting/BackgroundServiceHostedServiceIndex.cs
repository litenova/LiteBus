using System;
using System.Collections.Generic;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Extensions.Hosting;
using Microsoft.Extensions.Hosting;

namespace LiteBus.Runtime.Extensions.Microsoft.Hosting;

/// <summary>
///     Maps manifest background service implementation types to their resolved instances for manual host testing.
/// </summary>
internal sealed class BackgroundServiceHostedServiceIndex
{
    private readonly Dictionary<Type, IBackgroundService> _backgroundServicesByImplementationType = [];

    internal void Register(Type implementationType, IBackgroundService backgroundService)
    {
        ArgumentNullException.ThrowIfNull(implementationType);
        ArgumentNullException.ThrowIfNull(backgroundService);

        _backgroundServicesByImplementationType[implementationType] = backgroundService;
    }

    internal IHostedService GetHostedService<TBackgroundService>()
        where TBackgroundService : class, IBackgroundService
    {
        if (_backgroundServicesByImplementationType.TryGetValue(typeof(TBackgroundService), out var backgroundService))
        {
            return new BackgroundServiceHostWrapper(backgroundService);
        }

        throw new InvalidOperationException(
            $"No background service is registered for '{typeof(TBackgroundService).FullName}'. " +
            "Ensure the module registered the background service through the LiteBus host manifest.");
    }
}
