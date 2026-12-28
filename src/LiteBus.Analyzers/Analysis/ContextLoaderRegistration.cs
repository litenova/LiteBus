using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Describes one discovered LiteBus context loader implementation.
/// </summary>
internal sealed class ContextLoaderRegistration
{
    internal ContextLoaderRegistration(
        INamedTypeSymbol loaderType,
        ITypeSymbol messageType,
        ITypeSymbol contextType,
        Location location)
    {
        LoaderType = loaderType;
        MessageType = messageType;
        ContextType = contextType;
        Location = location;
    }

    internal INamedTypeSymbol LoaderType { get; }

    internal ITypeSymbol MessageType { get; }

    internal ITypeSymbol ContextType { get; }

    internal Location Location { get; }
}
