using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Options for the SQLite inbox store and schema bootstrap.
/// </summary>
public sealed record SqliteInboxStoreOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions, IMessageStoreRetentionOptions
{
    /// <summary>
    ///     Gets a value indicating whether the application host should create or upgrade the inbox schema on startup.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default. Set to <see langword="false" /> when external migrations own the schema.
    /// </value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="SqliteInboxSchemaInitializer" /> creates or upgrades schema on host
    ///     startup so schema creation runs before inbox processing starts. Production systems that use external
    ///     migrations should set this to <see langword="false" /> and apply the canonical SQL files from
    ///     <see cref="SqliteInboxSchema.SqlFiles" /> or scripts from
    ///     <see cref="SqliteInboxSchema.GetCreateScript(SqliteInboxStoreOptions?)" />.
    /// </remarks>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether startup should fail when the inbox table does not match
    ///     <see cref="SqliteInboxSchema.CurrentSchemaVersion" />.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="SqliteInboxSchemaInitializer" /> validates the schema during host
    ///     startup even if <see cref="EnsureSchemaCreationOnStartup" /> is <see langword="false" />. Validation runs
    ///     after ensure when both options are enabled. Manual callers can invoke
    ///     <see
    ///         cref="SqliteInboxSchema.ValidateAsync(SqliteConnectionFactory, SqliteInboxStoreOptions?, System.Threading.CancellationToken)" />
    ///     directly during deploy checks.
    /// </remarks>
    public bool ValidateSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether the inbox processor should use <see cref="SqliteInboxWorkSignal" /> to wake
    ///     up immediately when new inbox messages are persisted or committed in-process, with polling as a fallback.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    public bool UseWorkSignal { get; init; } = true;

    /// <summary>
    ///     Gets the duration terminal inbox rows remain before cleanup may delete them.
    /// </summary>
    /// <value>
    ///     Default is <see langword="null" />. When <see langword="null" />, terminal rows are not deleted automatically.
    /// </value>
    public TimeSpan? TerminalRetention { get; init; }

    /// <summary>
    ///     Gets the SQLite table name that stores inbox messages.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_inbox_messages</c>.
    /// </value>
    public string TableName { get; init; } = "litebus_inbox_messages";
}
