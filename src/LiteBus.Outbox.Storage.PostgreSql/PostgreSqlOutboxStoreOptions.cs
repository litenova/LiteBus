using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.PostgreSql;

namespace LiteBus.Outbox.Storage.PostgreSql;

/// <summary>
///     PostgreSQL outbox store and schema bootstrap options.
/// </summary>
public sealed record PostgreSqlOutboxStoreOptions : PostgreSqlSchemaStoreOptions, IPostgreSqlStoreTableOptions, IMessageStoreRetentionOptions
{
    /// <summary>
    ///     Whether the application host creates or upgrades the outbox schema on startup.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default. Set to <see langword="false" /> when an external migration tool owns
    ///     the schema.
    /// </value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="PostgreSqlOutboxSchemaInitializer" /> creates or upgrades the
    ///     schema on host startup, before outbox processing starts. Production systems that use Flyway, Liquibase, or
    ///     EF migrations should set this to <see langword="false" /> and apply the canonical SQL files from
    ///     <see cref="PostgreSqlOutboxSchema.SqlFiles" /> or scripts from
    ///     <see cref="PostgreSqlOutboxSchema.GetCreateScript(PostgreSqlOutboxStoreOptions?)" />.
    /// </remarks>
    public bool EnsureSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Whether startup fails when the outbox table does not match
    ///     <see cref="PostgreSqlOutboxSchema.CurrentSchemaVersion" />.
    /// </summary>
    /// <value>
    ///     <see langword="true" /> by default.
    /// </value>
    /// <remarks>
    ///     When <see langword="true" />, <see cref="PostgreSqlOutboxSchemaInitializer" /> validates the schema during
    ///     host startup even if <see cref="EnsureSchemaCreationOnStartup" /> is <see langword="false" />. Validation
    ///     runs after creation when both options are enabled. Callers can invoke
    ///     <c>PostgreSqlOutboxSchema.ValidateAsync</c> directly during deploy checks.
    /// </remarks>
    public bool ValidateSchemaCreationOnStartup { get; init; } = true;

    /// <summary>
    ///     Whether the outbox processor listens for PostgreSQL <c>NOTIFY</c> events after inserts, with polling as a
    ///     fallback.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> by default, which polls. Set to <see langword="true" /> to wake the processor on
    ///     insert notifications.
    /// </value>
    public bool UseListenNotify { get; init; }

    /// <summary>
    ///     Duration completed or published rows remain before cleanup may delete them.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. When <see langword="null" />, terminal rows are not deleted
    ///     automatically.
    /// </value>
    public TimeSpan? TerminalRetention { get; init; }

    /// <summary>
    ///     PostgreSQL schema that stores outbox messages.
    /// </summary>
    /// <value>
    ///     Default is <c>public</c>.
    /// </value>
    public string SchemaName { get; init; } = "public";

    /// <summary>
    ///     PostgreSQL table that stores outbox messages.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_outbox_messages</c>.
    /// </value>
    public string TableName { get; init; } = "litebus_outbox_messages";
}
