using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Describes one discovered LiteBus context loader implementation.
/// </summary>
internal sealed class ContextLoaderRegistration
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ContextLoaderRegistration" /> class.
    /// </summary>
    /// <param name="loaderType">The context loader type symbol.</param>
    /// <param name="messageType">The target message type symbol.</param>
    /// <param name="contextType">The loaded context type symbol.</param>
    /// <param name="location">The diagnostic location.</param>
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

    /// <summary>
    ///     Gets the context loader type symbol.
    /// </summary>
    internal INamedTypeSymbol LoaderType { get; }

    /// <summary>
    ///     Gets the target message type symbol.
    /// </summary>
    internal ITypeSymbol MessageType { get; }

    /// <summary>
    ///     Gets the loaded context type symbol.
    /// </summary>
    internal ITypeSymbol ContextType { get; }

    /// <summary>
    ///     Gets the diagnostic location.
    /// </summary>
    internal Location Location { get; }
}
