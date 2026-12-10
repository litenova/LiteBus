using System;
using Marten.Schema;

namespace LiteBus.Projections.Storage.Marten;

/// <summary>
///     The Marten document that carries one read-model row for <see cref="MartenProjectionTransactionRunner" />.
/// </summary>
/// <remarks>
///     <para>
///         The document identity is the escaped composite of the read-model CLR type name and the key text, so
///         one document holds every key of every read-model type without requiring the application to register
///         each read model with Marten. The payload is the serialized read model, which keeps the runner
///         store-neutral: the same JSON contract the relational adapters persist, written through the messaging
///         <c>IMessageSerializer</c>.
///     </para>
///     <para>
///         Marten creates the storage for this document on first use under its default auto-create setting; the
///         application only names it explicitly when it wants to pin the schema, with
///         <c>options.Schema.For&lt;MartenProjectionDocument&gt;()</c> in its Marten configuration.
///     </para>
///     <para>
///         The document carries <c>UseOptimisticConcurrency</c>, so a concurrent writer that commits first makes
///         the loser fail its commit. The runner maps that failure to
///         <see cref="ProjectionConcurrencyException" /> and retries stateful projections by reloading current
///         state and re-running the pure <c>Apply</c> function.
///     </para>
///     <para>
///         The properties are settable rather than init-only because Marten materializes documents through their
///         setters, the same documented exception the entity types of the relational adapters rely on.
///     </para>
/// </remarks>
[UseOptimisticConcurrency]
public sealed class MartenProjectionDocument
{
    /// <summary>
    ///     Gets or sets the escaped composite identity built from the read-model type name and the key text.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the assembly-qualified name of the read-model CLR type stored in this row.
    /// </summary>
    public string ReadModelType { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the deterministic key text the runner mapped from the read-model primary key.
    /// </summary>
    public string KeyText { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the serialized read-model payload.
    /// </summary>
    public string DataJson { get; set; } = string.Empty;

    /// <summary>
    ///     Gets or sets the last applied monotonic source version, or <see langword="null" /> when no version-guarded
    ///     write has stamped this row yet.
    /// </summary>
    public long? SourceVersion { get; set; }

    /// <summary>
    ///     Gets or sets the optimistic lock version observed on load and required on the next save.
    /// </summary>
    public int Version { get; set; }

    /// <summary>
    ///     Gets or sets the UTC timestamp when the row was created.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    ///     Gets or sets the UTC timestamp when the row was last updated.
    /// </summary>
    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    ///     Builds the escaped composite document identity for one read-model row.
    /// </summary>
    /// <param name="readModelTypeName">The assembly-qualified name of the read-model CLR type.</param>
    /// <param name="keyText">The deterministic key text mapped from the read-model primary key.</param>
    /// <returns>The document identity stored as <see cref="MartenProjectionDocument.Id" />.</returns>
    internal static string BuildId(string readModelTypeName, string keyText)
    {
        return string.Concat(
            Uri.EscapeDataString(readModelTypeName),
            "/",
            Uri.EscapeDataString(keyText));
    }
}
