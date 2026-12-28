using Microsoft.CodeAnalysis;

namespace LiteBus.Analyzers.Analysis;

/// <summary>
///     Describes one discovered LiteBus message type declared in a compilation.
/// </summary>
internal sealed class MessageTypeRegistration
{
    internal MessageTypeRegistration(INamedTypeSymbol messageType, Location location)
    {
        MessageType = messageType;
        Location = location;
    }

    internal INamedTypeSymbol MessageType { get; }

    internal Location Location { get; }
}
