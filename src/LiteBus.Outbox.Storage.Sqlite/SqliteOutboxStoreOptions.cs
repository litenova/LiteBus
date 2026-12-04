using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Defines SQLite outbox store and schema bootstrap options.
/// </summary>
public sealed record SqliteOutboxStoreOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions, IMessageStoreRetentionOptions
{
    /// <summary>
    ///     Gets a value indicating whether the application host should create or upgrade the outbox schema on startup.
    /// </summary>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="SqliteOutboxSchemaInitializer" /> creates or validates schema on host
    ///     startup so schema creation runs before outbox processing starts. Production systems that manage migrations
    ///     externally should set this to <see langword="false" /> and apply the canonical SQL files from
    ///     <see cref="SqliteOutboxSchema.SqlFiles" /> or scripts from
    ///     <see cref="SqliteOutboxSchema.GetCreateScript(SqliteOutboxStoreOptions?)" />.
    /// </remarks>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Gets a value indicating whether startup should fail when the outbox table does not match
    ///     <see cref="SqliteOutboxSchema.CurrentSchemaVersion" />.
    /// </summary>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="SqliteOutboxSchemaInitializer" /> validates the schema during host
    ///     startup even if <see cref="EnsureSchemaCreationOnStartup" /> is <see langword="false" />. Validation runs
    ///     after ensure when both options are enabled. Manual callers can invoke
    ///     <see cref="SqliteOutboxSchema.ValidateAsync(SqliteConnectionFactory, SqliteOutboxStoreOptions?, System.Threading.CancellationToken)" />
    ///     directly during deploy checks.
    /// </remarks>
    public bool ValidateSchemaCreationOnStartup { get; init; } = true;

    /// <inheritdoc />
    public TimeSpan? TerminalRetention { get; init; }

    /// <summary>
    ///     Gets the SQLite table name that stores outbox messages.
    /// </summary>
    public string TableName { get; init; } = "litebus_outbox_messages";
}
