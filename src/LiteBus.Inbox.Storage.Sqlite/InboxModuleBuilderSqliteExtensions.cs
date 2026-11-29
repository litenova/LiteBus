using System;
using LiteBus.Inbox.Abstractions;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Registers SQLite inbox storage through <see cref="InboxModuleBuilder" />.
/// </summary>
public static class InboxModuleBuilderSqliteExtensions
{
    /// <summary>
    ///     Registers the SQLite inbox store as an inbox child module.
    /// </summary>
    /// <param name="builder">The inbox module builder.</param>
    /// <param name="configure">The SQLite store configuration action.</param>
    /// <returns>The inbox module builder for chaining.</returns>
    public static InboxModuleBuilder UseSqliteStorage(
        this InboxModuleBuilder builder,
        Action<SqliteInboxModuleBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);
        return builder.RegisterStorage(new SqliteInboxModule(configure));
    }
}
