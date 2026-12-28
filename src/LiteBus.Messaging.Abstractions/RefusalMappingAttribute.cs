using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Transport-neutral refusal that an exception type maps to when it escapes a handler.
/// </summary>
/// <remarks>
///     Apply the attribute to an <see cref="Exception" /> subclass for its refusal code, kind, title,
///     and retryability, then register attributed types in an assembly during module configuration.
///     One attribute declares one refusal for one exception type. Registration resolves
///     <c>kind</c> by name to a <see cref="RefusalKind" /> and fails composition on an
///     unknown name. Prefer <c>nameof(RefusalKind.Invalid)</c> over a literal.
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
    ///     Creates a refusal mapping for one exception type.
    /// </summary>
    /// <param name="code">Exact refusal code, or a prefix pattern ending in <c>.*</c>.</param>
    /// <param name="kind">
    ///     <see cref="RefusalKind" /> name: <c>Denied</c>, <c>Invalid</c>, <c>Conflict</c>, <c>NotFound</c>,
    ///     or <c>Unavailable</c>.
    /// </param>
    /// <param name="title">Stable short title for the refusal.</param>
    /// <param name="retryable">Whether retrying the same request can succeed. Default is <see langword="false" />.</param>
    /// <exception cref="ArgumentException">
    ///     <paramref name="code" />, <paramref name="kind" />, or <paramref name="title" /> is
    ///     <see langword="null" />, empty, or whitespace.
    /// </exception>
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
    ///     Exact refusal code, or a prefix pattern ending in <c>.*</c>.
    /// </summary>
    public string Code { get; }

    /// <summary>
    ///     <see cref="RefusalKind" /> name this mapping resolves to at registration.
    /// </summary>
    public string Kind { get; }

    /// <summary>
    ///     Stable short title for the refusal.
    /// </summary>
    public string Title { get; }

    /// <summary>
    ///     Whether retrying the same request can succeed. Default is <see langword="false" />.
    /// </summary>
    public bool Retryable { get; }
}
