using System;
using System.Collections.Concurrent;
using LiteBus.Messaging.Abstractions;
using LiteBus.Auditing.Abstractions;

namespace LiteBus.Auditing.Recording;

/// <summary>
///     The mutable audit detail pushed by a handler during one mediation.
/// </summary>
internal sealed class AuditScopeState
{
    public AuditActor? Actor { get; set; }

    public string? TargetId { get; set; }

    public string? Reason { get; set; }

    /// <summary>
    ///     Gets the additional non-identifying properties attached by the handler.
    /// </summary>
    /// <remarks>
    ///     Event handlers running in parallel over one mediation write through <see cref="IAuditScope.WithProperty" />
    ///     concurrently, so this is a concurrent dictionary rather than a plain one. Two handlers racing to set the
    ///     same name still leave whichever landed last.
    /// </remarks>
    public ConcurrentDictionary<string, string> Properties { get; } = new(StringComparer.Ordinal);
}
