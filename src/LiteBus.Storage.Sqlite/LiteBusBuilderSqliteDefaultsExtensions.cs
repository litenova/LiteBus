using System;
using LiteBus.Runtime.Abstractions;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Registers the shared SQLite defaults at the root LiteBus composition boundary.
/// </summary>
public static class LiteBusBuilderSqliteDefaultsExtensions
{
    /// <summary>
    ///     Registers shared SQLite defaults every SQLite storage bridge without its own connection builds from.
    /// </summary>
    /// <param name="builder">The root LiteBus builder.</param>
    /// <param name="configure">The shared defaults configuration action.</param>
    /// <returns>The root builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.
    /// </exception>
    public static ILiteBusBuilder UseSqliteDefaults(
        this ILiteBusBuilder builder,
        Action<SqliteStorageDefaultsBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        builder.Modules.Register(new SqliteStorageDefaultsModule(configure));
        return builder;
    }

    /// <summary>
    ///     Registers shared SQLite defaults from a connection string.
    /// </summary>
    /// <param name="builder">The root LiteBus builder.</param>
    /// <param name="connectionString">A SQLite connection string, for example <c>Data Source=orders.db</c>.</param>
    /// <param name="configure">An optional callback for additional shared defaults configuration.</param>
    /// <returns>The root builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="connectionString" /> is null or whitespace.
    /// </exception>
    public static ILiteBusBuilder UseSqliteDefaults(
        this ILiteBusBuilder builder,
        string connectionString,
        Action<SqliteStorageDefaultsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return builder.UseSqliteDefaults(defaults =>
        {
            defaults.UseConnectionString(connectionString);
            configure?.Invoke(defaults);
        });
    }

    /// <summary>
    ///     Registers shared SQLite defaults from an existing connection factory the application owns.
    /// </summary>
    /// <param name="builder">The root LiteBus builder.</param>
    /// <param name="connectionFactory">The shared SQLite connection factory.</param>
    /// <param name="configure">An optional callback for additional shared defaults configuration.</param>
    /// <returns>The root builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="connectionFactory" /> is <see langword="null" />.
    /// </exception>
    public static ILiteBusBuilder UseSqliteDefaults(
        this ILiteBusBuilder builder,
        SqliteConnectionFactory connectionFactory,
        Action<SqliteStorageDefaultsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connectionFactory);

        return builder.UseSqliteDefaults(defaults =>
        {
            defaults.UseConnectionFactory(connectionFactory);
            configure?.Invoke(defaults);
        });
    }

    /// <summary>
    ///     Registers shared SQLite defaults from an existing caller-owned <see cref="SqliteConnection" />.
    /// </summary>
    /// <param name="builder">The root LiteBus builder.</param>
    /// <param name="connection">The open SQLite connection owned by the caller.</param>
    /// <param name="configure">An optional callback for additional shared defaults configuration.</param>
    /// <returns>The root builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="connection" /> is <see langword="null" />.
    /// </exception>
    public static ILiteBusBuilder UseSqliteDefaults(
        this ILiteBusBuilder builder,
        SqliteConnection connection,
        Action<SqliteStorageDefaultsBuilder>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connection);

        return builder.UseSqliteDefaults(defaults =>
        {
            defaults.UseConnection(connection);
            configure?.Invoke(defaults);
        });
    }
}
