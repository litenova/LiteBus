using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Inbox.Storage.PostgreSql;

/// <summary>
///     Configures PostgreSQL inbox storage: startup schema creation and validation, LISTEN/NOTIFY wake-up, terminal
///     retention, and schema and table names.
/// </summary>
public sealed record PostgreSqlInboxStoreOptions : PostgreSqlSchemaStoreOptions, IPostgreSqlStoreTableOptions, IMessageStoreRetentionOptions
{
    /// <summary>
    ///     Gets a value indicating whether the application host should create or upgrade the inbox schema on startup.
    /// </summary>
    /// <value>
    ///     Default is <see langword="true" />. The initializer creates or upgrades the schema at host startup, before
    ///     inbox processing starts.
    /// </value>
    /// <remarks>
    ///     Production systems that apply migrations with Flyway, Liquibase, or EF Core set this to
    ///     <see langword="false" /> and apply the SQL files in <see cref="PostgreSqlInboxSchema.SqlFiles" /> or the
    ///     script from <see cref="PostgreSqlInboxSchema.GetCreateScript(PostgreSqlInboxStoreOptions?)" />.
    /// </remarks>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether startup should fail when the inbox table does not match
    ///     <see cref="PostgreSqlInboxSchema.CurrentSchemaVersion" />.
    /// </summary>
    /// <value>
    ///     Default is <see langword="true" />.
    /// </value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="PostgreSqlInboxSchemaInitializer" /> validates the schema during host
    ///     startup even if <see cref="EnsureSchemaCreationOnStartup" /> is <see langword="false" />. Validation runs after
    ///     ensure when both options are enabled. Manual callers can invoke
    ///     <see
    ///         cref="PostgreSqlInboxSchema.ValidateAsync(Npgsql.NpgsqlDataSource, PostgreSqlInboxStoreOptions?, System.Threading.CancellationToken)" />
    ///     directly during deploy checks.
    /// </remarks>
    public bool ValidateSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether the inbox processor should listen for PostgreSQL
    ///     <c>NOTIFY</c> events after inserts, with polling as a fallback.
    /// </summary>
    /// <value>
    ///     Default is <see langword="false" />. When <see langword="true" />, inserts notify the processor and polling
    ///     remains the fallback.
    /// </value>
    public bool UseListenNotify { get; init; }

    /// <summary>
    ///     Duration completed inbox rows remain before cleanup may delete them.
    /// </summary>
    /// <value>
    ///     Default is <see langword="null" />. Terminal rows are not deleted automatically when this value is
    ///     <see langword="null" />.
    /// </value>
    public TimeSpan? TerminalRetention { get; init; }

    /// <summary>
    ///     Gets the PostgreSQL schema name that stores inbox messages.
    /// </summary>
    /// <value>
    ///     Default is <c>public</c>.
    /// </value>
    public string SchemaName { get; init; } = "public";

    /// <summary>
    ///     Gets the PostgreSQL table name that stores inbox messages.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_inbox_messages</c>.
    /// </value>
    public string TableName { get; init; } = "litebus_inbox_messages";
}
