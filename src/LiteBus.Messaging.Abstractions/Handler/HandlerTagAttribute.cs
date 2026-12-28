using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Assigns a single tag that selects the annotated handler for matching mediations.
/// </summary>
/// <example>
///     <code><![CDATA[
/// [HandlerTag("FrontEnd")]
/// public class CreateProductCommandValidator : ICommandPreHandler<CreateProductCommand>
/// {
///     // Runs only for mediations that request the FrontEnd tag.
/// }
/// ]]></code>
/// </example>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true)]
public sealed class HandlerTagAttribute : Attribute
{
    /// <summary>
    ///     Stores the tag that selects the annotated handler for matching mediations.
    /// </summary>
    /// <param name="tag">The tag that selects the annotated handler for matching mediations.</param>
    public HandlerTagAttribute(string tag)
    {
        Tag = tag;
    }

    /// <summary>
    ///     Gets the tag assigned to the annotated handler class.
    /// </summary>
    /// <value>The operational context tag that selects this handler for a mediation.</value>
    public string Tag { get; }
}
