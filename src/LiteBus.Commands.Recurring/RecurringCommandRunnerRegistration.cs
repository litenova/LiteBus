using System;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Registers one recurring background service with the aggregate deterministic runner.
/// </summary>
internal static class RecurringCommandRunnerRegistration
{
    /// <summary>
    ///     Adds the aggregate runner default and one closed recurring registration to its run collection.
    /// </summary>
    /// <typeparam name="TService">The closed recurring background-service type.</typeparam>
    /// <param name="configuration">The module configuration receiving the registrations.</param>
    internal static void Register<TService>(IModuleConfiguration configuration)
        where TService : IRecurringCommandRun
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.Register(DependencyDescriptor.ForDefaultPort(
            typeof(IRecurringCommandRunner),
            typeof(RecurringCommandRunner),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
            typeof(IRecurringCommandRun),
            serviceProvider => (IRecurringCommandRun?) serviceProvider.GetService(typeof(TService))
                ?? throw new LiteBusDependencyResolutionException(typeof(TService)),
            InstanceLifetime.Singleton));
    }
}
