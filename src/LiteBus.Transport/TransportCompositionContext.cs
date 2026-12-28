using System;

namespace LiteBus.Transport;

/// <summary>
///     Records which transport module claimed the single transport slot of a module configuration.
/// </summary>
internal sealed class TransportCompositionContext
{
    public Type? ClaimedBy { get; set; }
}
