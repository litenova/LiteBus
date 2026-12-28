using System;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Registers SQLite saga storage on a <see cref="SagaModuleBuilder" /> composition.
/// </summary>
public static class SagaModuleBuilderSqliteExtensions
{
    /// <summary>
    ///     Selects SQLite saga storage for the current saga composition.
    /// </summary>
    /// <param name="builder">Saga composition builder that receives the storage module.</param>
    /// <param name="configure">Connection and options for the SQLite saga store.</param>
    /// <returns>The same builder, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.</exception>
    /// <example>
    ///     Select SQLite saga storage with a connection string:
    ///     <code>
    ///         saga.UseSqliteStorage(builder => builder.UseConnectionString("Data Source=orders.db"));
    ///     </code>
    /// </example>
    public static SagaModuleBuilder UseSqliteStorage(
        this SagaModuleBuilder builder,
        Action<SqliteSagaModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.RegisterStorage(new SqliteSagaModule(configure));
    }
}
