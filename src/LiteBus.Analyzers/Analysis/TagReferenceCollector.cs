using System;
using System.Collections.Concurrent;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Collects tag strings referenced by mediation filters during compilation analysis.
/// </summary>
internal sealed class TagReferenceCollector
{
    private readonly ConcurrentDictionary<string, byte> _referencedTags = new(StringComparer.Ordinal);

    internal TagReferenceCollector()
    {
    }

    internal void Add(string tag)
    {
        _referencedTags.TryAdd(tag, 0);
    }

    internal bool Contains(string tag)
    {
        return _referencedTags.ContainsKey(tag);
    }
}
