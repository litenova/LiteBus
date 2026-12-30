using System.Collections.Immutable;
using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Describes one handler declaration that carries handler tags.
/// </summary>
internal sealed class TagHandlerOccurrence
{
    internal TagHandlerOccurrence(string handlerName, Location location, ImmutableArray<string> tags)
    {
        HandlerName = handlerName;
        Location = location;
        Tags = tags;
    }

    internal string HandlerName { get; }

    internal Location Location { get; }

    internal ImmutableArray<string> Tags { get; }
}
