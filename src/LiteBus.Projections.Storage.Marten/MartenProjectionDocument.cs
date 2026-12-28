using System;
using Marten.Schema;

namespace LiteBus.Projections.Storage.Marten;

/// <summary>
///     Marten document holding one read-model row, serialized as JSON.
/// </summary>
/// <remarks>
///     The document identity is the escaped composite of the read-model type name and the key text, so
///     one document type holds every key of every read-model type. The document carries optimistic
///     concurrency: a concurrent writer that commits first makes the loser fail its commit, and the
///     runner maps that failure to a concurrency exception and retries. Properties are settable because
///     Marten materializes documents through setters. Marten creates storage on first use under its
///     default auto-create setting.
/// </remarks>
[UseOptimisticConcurrency]
public sealed class MartenProjectionDocument
{
    /// <summary>
    ///     Escaped composite identity built from the read-model type name and the key text.
    /// </summary>
    public string Id { get; set; } = string.Empty;

    /// <summary>
    ///     Assembly-qualified name of the read-model type stored in this row.
    /// </summary>
    public string ReadModelType { get; set; } = string.Empty;

    /// <summary>
    ///     Deterministic key text mapped from the read-model primary key.
    /// </summary>
    public string KeyText { get; set; } = string.Empty;

    /// <summary>
    ///     Serialized read-model payload.
    /// </summary>
    public string DataJson { get; set; } = string.Empty;

    /// <summary>
    ///     Last applied monotonic source version, or <see langword="null" /> when no versioned
    ///     write has stamped this row yet.
    /// </summary>
    public long? SourceVersion { get; set; }

    /// <summary>
    ///     Optimistic lock version observed on load and required on the next save.
    /// </summary>
    public int Version { get; set; }

    /// <summary>
    ///     UTC timestamp when the row was created.
    /// </summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    ///     UTC timestamp when the row was last updated.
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
