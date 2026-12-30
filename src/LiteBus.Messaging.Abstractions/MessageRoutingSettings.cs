using System;
using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Configures message routing that determines which handlers participate in direct message mediation.
/// </summary>
public sealed class MessageRoutingSettings
{
    /// <summary>
    ///     Gets or initializes the collection of tags used to filter handlers during message mediation.
    /// </summary>
    /// <value>
    ///     When empty, all registered handlers are considered. Otherwise only handlers with at least one matching tag run.
    /// </value>
    public IEnumerable<string> Tags { get; init; } = [];

    /// <summary>
    ///     Gets or initializes a predicate that filters handlers after tag filtering.
    /// </summary>
    /// <value>
    ///     The default accepts every handler descriptor.
    /// </value>
    public Func<IHandlerDescriptor, bool> HandlerPredicate { get; init; } = _ => true;
}
