using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Defines SQLite inbox store and schema bootstrap options.
/// </summary>
public sealed record SqliteInboxStoreOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions, IMessageStoreRetentionOptions
{
    /// <summary>
    ///     Gets a value indicating whether the application host should create or upgrade the inbox schema on startup.
    /// </summary>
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
    public bool UseWorkSignal { get; init; } = true;

    /// <inheritdoc />
    public TimeSpan? TerminalRetention { get; init; }

    /// <summary>
    ///     Gets the SQLite table name that stores inbox messages.
    /// </summary>
    public string TableName { get; init; } = "litebus_inbox_messages";
}
