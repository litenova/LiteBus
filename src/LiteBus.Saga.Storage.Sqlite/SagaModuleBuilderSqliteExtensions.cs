using System;

namespace LiteBus.Saga.Storage.Sqlite;

/// <summary>
///     Provides SQLite storage extensions for <see cref="SagaModuleBuilder" />.
/// </summary>
public static class SagaModuleBuilderSqliteExtensions
{
    /// <summary>
    ///     Selects SQLite saga storage for the current saga composition.
    /// </summary>
    /// <param name="builder">The saga module builder.</param>
    /// <param name="configure">The SQLite saga storage configuration callback.</param>
    /// <returns>The current builder.</returns>
    public static SagaModuleBuilder UseSqliteStorage(
        this SagaModuleBuilder builder,
        Action<SqliteSagaModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.RegisterStorage(new SqliteSagaModule(configure));
    }
}
