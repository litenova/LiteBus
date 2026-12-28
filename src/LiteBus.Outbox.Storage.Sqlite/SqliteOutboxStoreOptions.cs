using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     SQLite outbox table name and schema startup options.
/// </summary>
public sealed record SqliteOutboxStoreOptions : SqliteSchemaStoreOptions, ISqliteStoreTableOptions, IMessageStoreRetentionOptions
{
    /// <summary>
    ///     Whether the host creates or upgrades the outbox schema on startup.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="SqliteOutboxSchemaInitializer" /> creates or validates schema on host
    ///     startup so schema creation runs before outbox processing starts. Production systems that manage migrations
    ///     externally should set this to <see langword="false" /> and apply the canonical SQL files from
    ///     <see cref="SqliteOutboxSchema.SqlFiles" /> or scripts from
    ///     <see cref="SqliteOutboxSchema.GetCreateScript(SqliteOutboxStoreOptions?)" />.
    /// </remarks>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Whether startup fails when the outbox table version differs from
    ///     <see cref="SqliteOutboxSchema.CurrentSchemaVersion" />.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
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
    ///     SQLite table that stores outbox messages.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_outbox_messages</c>.
    /// </value>
    public string TableName { get; init; } = "litebus_outbox_messages";
}
