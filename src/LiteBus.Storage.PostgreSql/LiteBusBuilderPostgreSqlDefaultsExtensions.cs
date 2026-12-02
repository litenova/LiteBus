using System;
using LiteBus.Runtime.Abstractions;
using Npgsql;

namespace LiteBus.Storage.PostgreSql;

/// <summary>
///     Registers the shared PostgreSQL defaults at the root LiteBus composition boundary.
/// </summary>
public static class LiteBusBuilderPostgreSqlDefaultsExtensions
{
    /// <summary>
    ///     Registers shared PostgreSQL defaults every PostgreSQL storage bridge without its own data source builds from.
    /// </summary>
    /// <param name="builder">The root LiteBus builder.</param>
    /// <param name="configure">The shared defaults configuration action.</param>
    /// <returns>The root builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.
    /// </exception>
    public static ILiteBusBuilder UsePostgreSqlDefaults(
        this ILiteBusBuilder builder,
        Action<PostgreSqlStorageDefaultsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        builder.Modules.Register(new PostgreSqlStorageDefaultsModule(configure));
        return builder;
    }

    /// <summary>
    ///     Registers shared PostgreSQL defaults from a connection string.
    /// </summary>
    /// <param name="builder">The root LiteBus builder.</param>
    /// <param name="connectionString">
    ///     A PostgreSQL connection string, for example
    ///     <c>Host=localhost;Database=orders;Username=app;Password=secret</c>.
    /// </param>
    /// <param name="configure">An optional callback for additional shared defaults configuration.</param>
    /// <returns>The root builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="connectionString" /> is null or whitespace.
    /// </exception>
    public static ILiteBusBuilder UsePostgreSqlDefaults(
        this ILiteBusBuilder builder,
        string connectionString,
        Action<PostgreSqlStorageDefaultsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return builder.UsePostgreSqlDefaults(defaults =>
        {
            defaults.UseConnectionString(connectionString);
            configure?.Invoke(defaults);
        });
    }

    /// <summary>
    ///     Registers shared PostgreSQL defaults from an existing data source the application owns.
    /// </summary>
    /// <param name="builder">The root LiteBus builder.</param>
    /// <param name="dataSource">The shared PostgreSQL data source.</param>
    /// <param name="configure">An optional callback for additional shared defaults configuration.</param>
    /// <returns>The root builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="dataSource" /> is <see langword="null" />.
    /// </exception>
    public static ILiteBusBuilder UsePostgreSqlDefaults(
        this ILiteBusBuilder builder,
        NpgsqlDataSource dataSource,
        Action<PostgreSqlStorageDefaultsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(dataSource);

        return builder.UsePostgreSqlDefaults(defaults =>
        {
            defaults.UseDataSource(dataSource);
            configure?.Invoke(defaults);
        });
    }
}
