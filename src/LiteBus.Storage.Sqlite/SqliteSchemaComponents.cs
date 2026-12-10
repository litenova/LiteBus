namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Identifies LiteBus SQLite store components tracked in the schema version metadata table.
/// </summary>
public static class SqliteSchemaComponents
{
    /// <summary>
    ///     The inbox store component name.
    /// </summary>
    public const string Inbox = "inbox";

    /// <summary>
    ///     The outbox store component name.
    /// </summary>
    public const string Outbox = "outbox";

    /// <summary>
    ///     The saga store component name.
    /// </summary>
    public const string Saga = "saga";

    /// <summary>
    ///     The command idempotency store component name.
    /// </summary>
    public const string Idempotency = "idempotency";

    /// <summary>
    ///     The recurring command lease store component name.
    /// </summary>
    public const string RecurringLeases = "recurring-leases";

    /// <summary>
    ///     The recurring command occurrence store component name.
    /// </summary>
    public const string RecurringOccurrences = "recurring-occurrences";

    /// <summary>
    ///     The audit records store component name.
    /// </summary>
    public const string AuditRecords = "audit-records";

    /// <summary>
    ///     The audit segment heads store component name.
    /// </summary>
    public const string AuditHeads = "audit-heads";

    /// <summary>
    ///     The audit checkpoints store component name.
    /// </summary>
    public const string AuditCheckpoints = "audit-checkpoints";
}
