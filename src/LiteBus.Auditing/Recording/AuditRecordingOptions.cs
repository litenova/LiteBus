using System;
using System.Collections.Generic;
using LiteBus.Auditing.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Auditing.Recording;

/// <summary>
///     Holds what <see cref="AuditingModuleBuilder" /> recorded about turning mediations into audit records: which axes
///     produce records, and the trail, writer, actor resolver and outcome mapper an application supplied.
/// </summary>
/// <remarks>
///     Registered as a singleton so the <c>litebus.audit.trail</c> diagnostic check and the composition section read
///     the same configuration the module built from.
/// </remarks>
internal sealed class AuditRecordingOptions
{
    private readonly List<Action<ICompositionModel>> _checks = [];

    public bool RequireRecord { get; set; }

    public bool Commands { get; set; }

    public bool Queries { get; set; }

    public bool Events { get; set; }

    public bool AnyAxis => Commands || Queries || Events;

    public object? Trail { get; set; }

    public InstanceLifetime TrailLifetime { get; set; } = InstanceLifetime.Scoped;

    public object? RecordWriter { get; set; }

    public InstanceLifetime RecordWriterLifetime { get; set; } = InstanceLifetime.Scoped;

    public object? ActorResolver { get; set; }

    public InstanceLifetime ActorResolverLifetime { get; set; } = InstanceLifetime.Scoped;

    public IAuditOutcomeMapper? OutcomeMapper { get; set; }

    public IReadOnlyList<Action<ICompositionModel>> Checks => _checks;

    public string? RecordWriterDescription => Describe(RecordWriter, RecordWriterLifetime);

    public string? TrailDescription => Describe(Trail, TrailLifetime);

    public string? ActorResolverDescription => Describe(ActorResolver, ActorResolverLifetime);

    /// <summary>
    ///     Adds a composition check over the audit declarations.
    /// </summary>
    /// <param name="check">The check, which throws to fail composition.</param>
    public void AddCheck(Action<ICompositionModel> check)
    {
        ArgumentNullException.ThrowIfNull(check);

        _checks.Add(check);
    }

    private static string? Describe(object? component, InstanceLifetime lifetime)
    {
        return component switch
        {
            null => null,
            Type type => $"{type.Name} ({lifetime})",
            var instance => $"{instance.GetType().Name} (Singleton)"
        };
    }
}
