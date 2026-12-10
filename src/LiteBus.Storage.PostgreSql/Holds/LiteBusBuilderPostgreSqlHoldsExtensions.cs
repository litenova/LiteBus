using System;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     Registers the PostgreSQL hold provider at the root LiteBus composition boundary.
/// </summary>
public static class LiteBusBuilderPostgreSqlHoldsExtensions
{
    /// <summary>
    ///     Registers <see cref="Holds.PostgreSqlHoldsModule" /> so the <c>IHoldProvider</c> port resolves to
    ///     <see cref="Holds.PostgreSqlHoldProvider" /> scoped to the current unit of work.
    /// </summary>
    /// <param name="builder">The root LiteBus builder.</param>
    /// <returns>The root builder for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Call during <c>AddLiteBus</c> composition, for example
    ///     <c>liteBus.UsePostgreSqlHolds()</c> alongside <c>liteBus.UsePostgreSqlDefaults(...)</c>. The provider
    ///     reads the ambient connection and transaction from <see cref="IPostgreSqlTransactionProvider" /> in the
    ///     mediation scope, so the application registers and activates that provider as part of its unit of work.
    ///     A repeated call registers nothing twice.
    /// </remarks>
    public static ILiteBusBuilder UsePostgreSqlHolds(this ILiteBusBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Modules.UsePostgreSqlHolds();
        return builder;
    }
}
