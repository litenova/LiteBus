namespace LiteBus.Auditing.Storage.EntityFrameworkCore;

/// <summary>
///     Schema and table names for the Entity Framework Core audit store.
/// </summary>
/// <remarks>
///     <para>
///         The application holds these options and passes them to
///         <see cref="AuditEntityFrameworkCoreModelExtensions.GetModelBuilderConfiguration" /> from
///         <c>OnModelCreating</c>. The chain store never reads table names itself: it queries through
///         <see cref="IAuditDbContext" />, so the model configuration is the one place schema names live.
///     </para>
/// </remarks>
public sealed record EntityFrameworkCoreAuditStoreOptions
{
    /// <summary>
    ///     Database schema name that stores audit records, segment heads, and checkpoints.
    /// </summary>
    /// <value>
    ///     Default is <c>public</c>.
    /// </value>
    public string SchemaName { get; init; } = "public";

    /// <summary>
    ///     Table name that stores the default audit documents.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_audit_records</c>.
    /// </value>
    /// <remarks>
    ///     A custom document type keeps the table its application maps, so this name applies only when the
    ///     model configuration maps <see cref="EfCoreAuditRecord" />.
    /// </remarks>
    public string AuditRecordsTableName { get; init; } = "litebus_audit_records";

    /// <summary>
    ///     Table name that stores audit segment heads.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_audit_segment_heads</c>.
    /// </value>
    public string SegmentHeadsTableName { get; init; } = "litebus_audit_segment_heads";

    /// <summary>
    ///     Table name that stores audit checkpoints.
    /// </summary>
    /// <value>
    ///     Default is <c>litebus_audit_checkpoints</c>.
    /// </value>
    public string CheckpointsTableName { get; init; } = "litebus_audit_checkpoints";
}
