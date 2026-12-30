using System;
using LiteBus.Auditing.Abstractions;
using System.Collections.Generic;
using LiteBus.Auditing.Capture;
using LiteBus.Auditing.Checkpoints;
using LiteBus.Auditing.Linking;
using LiteBus.Auditing.Recording;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Auditing;

/// <summary>
///     Reports the effective auditing composition: the capture mode, the chain pieces, and the store they run on.
/// </summary>
/// <remarks>
///     <para>
///         The section snapshots the auditing options while the module builds. When the store cannot join the
///         business transaction, composition sets a requested WithChange capture aside and selects
///         AfterCommitThroughOutbox instead; the requested mode, the effective mode, and the reason are all
///         reported here rather than applied silently.
///     </para>
///     <para>
///         The value <see cref="GetData" /> returns holds ordinal string keys, lists, and primitives, so the
///         composition export stays deterministic.
///     </para>
/// </remarks>
public sealed class AuditingCompositionSection : ICompositionSectionSource
{
    private readonly string _requestedCapture;

    private readonly string _effectiveCapture;

    private readonly string _captureSelection;

    private readonly string _link;

    private readonly bool _linkApplies;

    private readonly bool _chainEnabled;

    private readonly string? _store;

    private readonly string? _trail;

    private readonly string? _document;

    private readonly string? _mapper;

    private readonly string? _segmenter;

    private readonly string? _scheme;

    private readonly string? _checkpointPolicy;

    private readonly IReadOnlyList<string> _signers;

    private readonly IReadOnlyList<string> _publishers;

    private readonly IReadOnlyList<string> _sources;

    private readonly double? _unlinkedAfterSeconds;

    private readonly double? _checkpointStaleAfterSeconds;

    private readonly bool? _erasureNotices;

    private readonly AuditLinkSweepHostOptions _linkSweep;

    private readonly CheckpointPublishHostOptions _checkpointPublishing;

    private readonly AuditRecordingOptions? _recording;

    /// <summary>
    ///     Creates a composition section that snapshots <paramref name="options" /> with the requested and
    ///     effective capture modes in <paramref name="resolution" />.
    /// </summary>
    /// <param name="options">The auditing configuration to snapshot.</param>
    /// <param name="resolution">The requested and effective capture modes.</param>
    /// <param name="checkpointPolicy">The checkpoint policy description, or <see langword="null" /> when the chain is off.</param>
    /// <param name="recording">The record-production settings: axes, record writer, and actor resolver.</param>
    internal AuditingCompositionSection(
        AuditingOptions options,
        AuditCaptureResolution resolution,
        string? checkpointPolicy,
        AuditRecordingOptions? recording = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(resolution);

        _requestedCapture = CaptureName(resolution.Requested);
        _effectiveCapture = CaptureName(resolution.Effective);
        _captureSelection = resolution.OutboxSelectedBecauseStoreCannotJoinTransaction
            ? "automatic: the audit store cannot join the business transaction"
            : "configured";
        _link = AuditCaptureValidator.EffectiveLink(resolution.Effective).ToString();
        _chainEnabled = options.Chain is not null;
        _linkApplies = _chainEnabled;
        _store = TypeName(options.ChainStoreType);
        _trail = TypeName(options.TrailType);
        _document = TypeName(options.Chain?.DocumentType ?? options.StoreDefaultDocumentType);
        _mapper = TypeName(options.Chain?.MapperType ?? options.StoreDefaultMapperType);
        _segmenter = TypeName(options.Chain?.SegmenterType ?? options.StoreDefaultSegmenterType);
        _scheme = options.Chain?.SchemeName;
        _checkpointPolicy = checkpointPolicy;
        _signers = TypeNames(options.Chain?.SignerTypes);
        _publishers = TypeNames(options.Chain?.PublisherTypes);
        _sources = TypeNames(options.Chain?.SourceTypes);
        _unlinkedAfterSeconds = options.Chain?.UnlinkedAfter.TotalSeconds;
        _checkpointStaleAfterSeconds = options.Chain?.CheckpointStaleAfter?.TotalSeconds;
        _erasureNotices = options.Chain?.PublishErasureNotices;
        _linkSweep = options.LinkSweep;
        _checkpointPublishing = options.CheckpointPublishing;
        _recording = recording;
    }

    /// <inheritdoc />
    public string SectionName => "auditing";

    /// <inheritdoc />
    public object? GetData()
    {
        SortedDictionary<string, object?> data = new(StringComparer.Ordinal)
        {
            ["captureEffective"] = _effectiveCapture,
            ["captureRequested"] = _requestedCapture,
            ["captureSelection"] = _captureSelection,
            ["chainEnabled"] = _chainEnabled,
            ["checkpointPolicy"] = _checkpointPolicy,
            ["checkpointStaleAfterSeconds"] = _checkpointStaleAfterSeconds,
            ["document"] = _document,
            ["erasureNotices"] = _erasureNotices,
            ["link"] = _link,
            ["linkApplies"] = _linkApplies,
            ["mapper"] = _mapper,
            ["publishers"] = _publishers,
            ["scheme"] = _scheme,
            ["segmenter"] = _segmenter,
            ["signers"] = _signers,
            ["sources"] = _sources,
            ["store"] = _store,
            ["trail"] = _trail,
            ["checkpointPublishingEnabled"] = _checkpointPublishing.Enabled,
            ["linkSweepEnabled"] = _linkSweep.Enabled,
            ["unlinkedAfterSeconds"] = _unlinkedAfterSeconds,
        };

        if (_recording is not null)
        {
            data["axes"] = Axes(_recording);
            data["recordWriter"] = _recording.RecordWriterDescription ?? "built-in";

            // No actor resolver is a real attribution rule, not an absence of one: the built-in writer then
            // attributes an authenticated principal from the execution identity. Naming it keeps the rule
            // visible beside the writer that applies it.
            data["actorResolver"] = _recording.ActorResolverDescription ?? "principal";
        }

        return data;
    }

    private static List<string> Axes(AuditRecordingOptions recording)
    {
        List<string> axes = [];

        if (recording.Commands)
        {
            axes.Add("commands");
        }

        if (recording.Queries)
        {
            axes.Add("queries");
        }

        if (recording.Events)
        {
            axes.Add("events");
        }

        return axes;
    }

    private static string CaptureName(AuditCapture capture)
    {
        return capture switch
        {
            AuditCapture.WithChangeCapture => nameof(AuditCapture.WithChange),
            AuditCapture.AfterCommitThroughOutboxCapture => nameof(AuditCapture.AfterCommitThroughOutbox),
            AuditCapture.BeforeAndOutcomeCapture => nameof(AuditCapture.BeforeAndOutcome),
            _ => capture.GetType().Name,
        };
    }

    private static List<string> TypeNames(IReadOnlyList<Type>? types)
    {
        if (types is null || types.Count == 0)
        {
            return [];
        }

        List<string> names = new(types.Count);

        foreach (var type in types)
        {
            names.Add(TypeName(type) ?? type.Name);
        }

        return names;
    }

    private static string? TypeName(Type? type)
    {
        return type?.FullName ?? type?.Name;
    }
}
