using System;
using LiteBus.Runtime.Abstractions;
using LiteBus.Storage.PostgreSql.Holds;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     Registers the PostgreSQL hold provider module through <see cref="IModuleRegistry" />.
/// </summary>
public static class ModuleRegistryPostgreSqlHoldsExtensions
{
    /// <summary>
    ///     Registers <see cref="PostgreSqlHoldsModule" /> so the <c>IHoldProvider</c> port resolves to
    ///     <see cref="PostgreSqlHoldProvider" /> scoped to the current unit of work.
    /// </summary>
    /// <param name="registry">The module registry receiving the registration.</param>
    /// <returns>The current registry for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="registry" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     A repeated call registers nothing twice: when the module is already registered the registry is
    ///     returned unchanged.
    /// </remarks>
    public static IModuleRegistry UsePostgreSqlHolds(this IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        if (!registry.IsModuleRegistered<PostgreSqlHoldsModule>())
        {
            registry.Register(new PostgreSqlHoldsModule());
        }

        return registry;
    }
}
