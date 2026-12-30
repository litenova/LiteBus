using System;
using LiteBus.Saga;

namespace LiteBus.Saga.Storage.PostgreSql;

/// <summary>
///     Adds PostgreSQL saga storage selection to <see cref="SagaModuleBuilder" />.
/// </summary>
/// <example>
///     Select PostgreSQL saga storage with a connection string when the module should own the created
///     data source:
///     <code>
///         sagaBuilder.UsePostgreSqlStorage(postgres =>
///         {
///             postgres.UseConnectionString(configuration.GetConnectionString("OrdersDb")!);
///         });
///     </code>
/// </example>
public static class SagaModuleBuilderPostgreSqlExtensions
{
    /// <summary>
    ///     Selects PostgreSQL saga storage for the current saga composition.
    /// </summary>
    /// <param name="builder">The saga module builder that receives the storage registration.</param>
    /// <param name="configure">The action that configures <see cref="PostgreSqlSagaModuleBuilder" />.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.
    /// </exception>
    public static SagaModuleBuilder UsePostgreSqlStorage(
        this SagaModuleBuilder builder,
        Action<PostgreSqlSagaModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.RegisterStorage(new PostgreSqlSagaModule(configure));
    }
}
