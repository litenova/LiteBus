using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Assigns multiple tags that select the annotated handler for matching mediations.
/// </summary>
/// <example>
///     <code><![CDATA[
/// [HandlerTags("FrontEnd", "ServiceBus")]
/// public class CreateProductCommandValidator : ICommandPreHandler<CreateProductCommand>
/// {
///     // Runs only for mediations that request the FrontEnd or ServiceBus tag.
/// }
/// ]]></code>
/// </example>
[AttributeUsage(AttributeTargets.Class)]
public sealed class HandlerTagsAttribute : Attribute
{
    /// <summary>
    ///     Stores the tags that select the annotated handler for matching mediations.
    /// </summary>
    /// <param name="tags">The tags that select the annotated handler for matching mediations.</param>
    public HandlerTagsAttribute(params string[] tags)
    {
        Tags = tags;
    }

    /// <summary>
    ///     Gets the tags assigned to the annotated handler class.
    /// </summary>
    /// <value>The operational context tags that select this handler for a mediation.</value>
    public string[] Tags { get; }
}
