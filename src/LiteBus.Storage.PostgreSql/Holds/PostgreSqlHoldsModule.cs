using System;
using System.Linq;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Storage.PostgreSql.Holds;

/// <summary>
///     Module that registers <see cref="PostgreSqlHoldProvider" /> as the scoped <see cref="IHoldProvider" /> port.
/// </summary>
/// <remarks>
///     <para>
///         Register through <c>liteBus.UsePostgreSqlHolds()</c> at the root LiteBus composition boundary. The
///         provider resolves <see cref="IPostgreSqlTransactionProvider" /> from the current scope on every
///         resolution, so holds run on the same connection and transaction as the unit of work that the
///         application activated in that scope.
///     </para>
///     <para>
///         The registration replaces the LiteBus default port registration that <c>UseHolds</c> installs for the
///         in-process provider, whichever module builds first. An <see cref="IHoldProvider" /> the application
///         registered explicitly is not replaced: building this module then fails composition and names both
///         registrations, so the application removes the duplicate instead of silently losing one.
///     </para>
/// </remarks>
public sealed class PostgreSqlHoldsModule : IModule
{
    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var descriptor = new DependencyDescriptor(
            typeof(IHoldProvider),
            services => new PostgreSqlHoldProvider(
                services.GetService(typeof(IPostgreSqlTransactionProvider)) as IPostgreSqlTransactionProvider),
            InstanceLifetime.Scoped);

        var existing = configuration.DependencyRegistry.FirstOrDefault(
            static candidate => candidate.DependencyType == typeof(IHoldProvider) && !candidate.IsCollectionRegistration);

        if (existing is null)
        {
            configuration.DependencyRegistry.Register(descriptor);
            return;
        }

        if (existing.IsLiteBusDefault)
        {
            configuration.DependencyRegistry.Replace(descriptor);
            return;
        }

        throw new LiteBusConfigurationException(
            $"Service type '{typeof(IHoldProvider).FullName}' is already registered explicitly " +
            $"with implementation '{Describe(existing)}'. UsePostgreSqlHolds replaces only the LiteBus default " +
            "IHoldProvider registration; remove the explicit registration or do not call UsePostgreSqlHolds().");
    }

    /// <summary>
    ///     Describes one existing hold provider binding for a conflict message.
    /// </summary>
    /// <param name="descriptor">The descriptor already registered for <see cref="IHoldProvider" />.</param>
    /// <returns>A short description of the binding.</returns>
    private static string Describe(DependencyDescriptor descriptor)
    {
        if (descriptor.ImplementationType is not null)
        {
            return descriptor.ImplementationType.FullName ?? descriptor.ImplementationType.Name;
        }

        if (descriptor.Instance is not null)
        {
            return descriptor.Instance.GetType().FullName ?? descriptor.Instance.GetType().Name;
        }

        return "factory registration";
    }
}
