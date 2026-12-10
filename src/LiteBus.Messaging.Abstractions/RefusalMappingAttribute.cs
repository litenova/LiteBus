using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Declares the transport-neutral refusal an exception type maps to when it escapes a handler.
/// </summary>
/// <remarks>
///     <para>
///         Apply this attribute to an <see cref="Exception" /> subclass to state the refusal code, kind, title, and
///         retryability beside the failure it describes, then call
///         <c>IRefusalWriter.AddFromAssembly</c> during module configuration to register every attributed exception
///         type in the assembly. One attribute declares one refusal for one exception type.
///     </para>
///     <para>
///         <c>kind</c> names a <see cref="RefusalKind" />: <c>Denied</c>, <c>Invalid</c>,
///         <c>Conflict</c>, <c>NotFound</c>, or <c>Unavailable</c>. The kind travels as its name because an attribute
///         argument cannot carry a <see cref="RefusalKind" /> record; registration resolves the name back to the
///         kind, and an unknown name fails composition. Prefer
///         <c>nameof(RefusalKind.Invalid)</c> over a literal so a rename breaks the build instead of the host.
///     </para>
/// </remarks>
/// <example>
///     <code><![CDATA[
/// [RefusalMapping("shop.order-limit", nameof(RefusalKind.Invalid), "Order limit exceeded")]
/// public sealed class OrderLimitExceededException : Exception;
/// ]]></code>
/// </example>
[AttributeUsage(AttributeTargets.Class, Inherited = false, AllowMultiple = false)]
public sealed class RefusalMappingAttribute : Attribute
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="RefusalMappingAttribute" /> class.
    /// </summary>
    /// <param name="code">The exact refusal code, or a prefix pattern ending in <c>.*</c>.</param>
    /// <param name="kind">The <see cref="RefusalKind" /> name: <c>Denied</c>, <c>Invalid</c>, <c>Conflict</c>, <c>NotFound</c>, or <c>Unavailable</c>.</param>
    /// <param name="title">The stable short title.</param>
    /// <param name="retryable">Whether retrying the same request can succeed.</param>
    public RefusalMappingAttribute(string code, string kind, string title, bool retryable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        Code = code;
        Kind = kind;
        Title = title;
        Retryable = retryable;
    }

    /// <summary>
    ///     Gets the exact refusal code, or a prefix pattern ending in <c>.*</c>.
    /// </summary>
    public string Code { get; }

    /// <summary>
    ///     Gets the <see cref="RefusalKind" /> name this mapping resolves to at registration.
    /// </summary>
    public string Kind { get; }

    /// <summary>
    ///     Gets the stable short title.
    /// </summary>
    public string Title { get; }

    /// <summary>
    ///     Gets a value indicating whether retrying the same request can succeed.
    /// </summary>
    public bool Retryable { get; }
}
