using System;
using System.Text.Json.Serialization;
using LiteBus.Saga.Abstractions;
using Marten.Schema;

namespace LiteBus.Saga.Storage.Marten;

/// <summary>
///     Carries one saga instance as a Marten document for <see cref="MartenSagaStore" />.
/// </summary>
/// <remarks>
///     <para>
///         The document identity is the escaped composite of the normalized tenant identifier, the saga definition
///         identifier, and the correlation identifier, so the tenant participates in the key exactly as it does in
///         the relational saga stores and two tenants never share a row. The parts are also stored as scalar
///         properties so queries filter on them without unpacking the identity.
///     </para>
///     <para>
///         Marten creates the storage for this document on first use under its default auto-create setting; the
///         application only names it explicitly when it wants to pin the schema, with
///         <c>options.Schema.For&lt;MartenSagaDocument&gt;()</c> in its Marten configuration.
///     </para>
///     <para>
///         The properties carry setters because Marten materializes documents through them.
///     </para>
/// </remarks>
[UseOptimisticConcurrency]
public sealed class MartenSagaDocument
{
    /// <summary>
    ///     Escaped composite identity built from the tenant, saga definition, and correlation identifiers.
    /// </summary>
    /// <value>
    ///     The empty string at declaration. The store builds the composite identity on every save.
    /// </value>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    ///     Correlation identifier that groups related saga messages for one saga instance.
    /// </summary>
    /// <value>
    ///     The empty string at declaration.
    /// </value>
    public string CorrelationId { get; set; } = string.Empty;

    /// <summary>
    ///     Saga definition identifier that resolves the state shape and the storage partition for the instance.
    /// </summary>
    /// <value>
    ///     The empty string at declaration.
    /// </value>
    public string SagaDefinitionId { get; set; } = string.Empty;

    /// <summary>
    ///     Normalized tenant identifier that scopes the row to one tenant.
    /// </summary>
    /// <value>
    ///     The empty string for an unscoped saga row.
    /// </value>
    public string TenantId { get; set; } = string.Empty;

    /// <summary>
    ///     Serialized saga state, stored as JSON and deserialized on load.
    /// </summary>
    /// <value>
    ///     The empty string at declaration.
    /// </value>
    public string StateJson { get; set; } = string.Empty;

    /// <summary>
    ///     Optimistic lock version observed on load and required on the next save.
    /// </summary>
    /// <value>
    ///     <c>0</c> at declaration. The store sets <c>1</c> on insert and increments it on every save.
    /// </value>
    public int Version { get; set; }

    /// <summary>
    ///     Lifecycle state stored for the saga instance, with completion recorded as
    ///     <see cref="SagaStatus.Completed" /> and no separate completion flag.
    /// </summary>
    /// <value>
    ///     <see cref="SagaStatus.Running" /> at declaration.
    /// </value>
    public SagaStatus Status { get; set; }

    /// <summary>
    ///     Completion flag carried by documents written before the lifecycle state column existed.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> on new writes. A stored <see langword="true" /> reads back through
    ///     <see cref="EffectiveStatus" /> and clears on the next save.
    /// </value>
    [JsonPropertyName("isCompleted")]
    public bool? LegacyIsCompleted { get; set; }

    /// <summary>
    ///     Lifecycle state a reader must observe for this document, lifting a legacy completion flag to
    ///     <see cref="SagaStatus.Completed" />.
    /// </summary>
    /// <value>
    ///     Derived on each read from <see cref="Status" /> and <see cref="LegacyIsCompleted" />.
    /// </value>
    public SagaStatus EffectiveStatus =>
        Status == SagaStatus.Running && LegacyIsCompleted == true
            ? SagaStatus.Completed
            : Status;

    /// <summary>
    ///     Reason stored alongside a non-running lifecycle state.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> unless the writer recorded a reason.
    /// </value>
    public string? StatusReason { get; set; }

    /// <summary>
    ///     Identifier of the durable inbox message most recently applied to this saga row.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> until a message applies to the row.
    /// </value>
    public Guid? LastAppliedMessageId { get; set; }

    /// <summary>
    ///     UTC time when the row was created, stamped by the store clock on insert.
    /// </summary>
    /// <value>
    ///     The zero value of <see cref="DateTimeOffset" /> at declaration.
    /// </value>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    ///     UTC time when the row was last updated, stamped by the store clock on every save.
    /// </summary>
    /// <value>
    ///     The zero value of <see cref="DateTimeOffset" /> at declaration.
    /// </value>
    public DateTimeOffset UpdatedAt { get; set; }
}
