using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Describes one discovered LiteBus handler registration candidate.
/// </summary>
internal sealed class HandlerRegistration
{
    internal HandlerRegistration(
        INamedTypeSymbol handlerType,
        ITypeSymbol messageType,
        string pipeline,
        Location location)
    {
        HandlerType = handlerType;
        MessageType = messageType;
        Pipeline = pipeline;
        Location = location;
    }

    internal INamedTypeSymbol HandlerType { get; }

    internal ITypeSymbol MessageType { get; }

    internal string Pipeline { get; }

    internal Location Location { get; }
}
