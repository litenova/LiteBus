using System;
using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Answer returned by a shortcut for a result-producing message: the supplied result, a denial, or no answer.
/// </summary>
/// <typeparam name="TMessageResult">The result type the message produces.</typeparam>
/// <remarks>
///     <para>
///         <see cref="None" /> is the default, so a shortcut with no answer returns it without allocating. Answering always supplies the result, because the caller is owed the value the main handler would have produced.
///     </para>
///     <para>
///         Answering reports <see cref="MediationOutcome.Answered" />. A shortcut may also deny, which reports <see cref="MediationOutcome.Denied" /> exactly as a guard denial does, but only when the refusal can only be decided at the shortcut stage, such as an idempotency claim. Anything a guard could decide belongs to a guard.
///     </para>
/// </remarks>
/// <example>
///     Answer a stream query with no items by supplying an empty sequence:
///     <code><![CDATA[
/// Shortcut<IAsyncEnumerable<Product>>.Answer(AsyncEnumerable.Empty<Product>())
///     ]]></code>
/// </example>
public readonly struct Shortcut<TMessageResult> : IEquatable<Shortcut<TMessageResult>>
{
    private Shortcut(bool isAnswered, bool isDenied, TMessageResult? result, string? reason, string? code)
    {
        IsAnswered = isAnswered;
        IsDenied = isDenied;
        Result = result;
        Reason = reason;
        Code = code;
    }

    /// <summary>
    ///     Gets the shortcut returned when the message should proceed to the main handler.
    /// </summary>
    /// <value>The default value, so returning it allocates nothing.</value>
    public static Shortcut<TMessageResult> None => default;

    /// <summary>
    ///     Gets a value indicating whether the shortcut answered the message.
    /// </summary>
    /// <value><see langword="true" /> when the main handler must not run.</value>
    public bool IsAnswered { get; }

    /// <summary>
    ///     Gets a value indicating whether the shortcut denied the message.
    /// </summary>
    /// <value><see langword="true" /> when the message is denied.</value>
    public bool IsDenied { get; }

    /// <summary>
    ///     Gets the result the shortcut supplied.
    /// </summary>
    /// <value>
    ///     The value the caller receives when <see cref="IsAnswered" /> is <see langword="true" />. A shortcut may answer
    ///     with <see langword="null" /> when the result type is nullable. A denial carries no result, because a refusal
    ///     does not owe the caller the value the main handler would have produced.
    /// </value>
    public TMessageResult? Result { get; }

    /// <summary>
    ///     Gets the reason the shortcut answered or denied.
    /// </summary>
    /// <value>
    ///     The reason, which reaches completion handlers and the audit trail, or <see langword="null" /> when the
    ///     shortcut gave none. A denial always carries one.
    /// </value>
    public string? Reason { get; }

    /// <summary>
    ///     Gets the machine-readable code for the answer or the denial.
    /// </summary>
    /// <value>
    ///     The code, or <see langword="null" /> when the shortcut supplied none. Refusal mappers and metrics switch on the code instead of parsing <see cref="Reason" />.
    /// </value>
    public string? Code { get; }

    /// <summary>
    ///     Answers the message with the given result, so the main handler never runs.
    /// </summary>
    /// <param name="result">The value the caller receives in place of the one the main handler would have produced.</param>
    /// <param name="reason">Why the answer was already known, recorded by completion handlers and the audit trail.</param>
    /// <param name="code">A machine-readable code a completion handler or a metric can switch on.</param>
    /// <returns>A shortcut that stops the pipeline and reports <see cref="MediationOutcome.Answered" />.</returns>
    public static Shortcut<TMessageResult> Answer(TMessageResult result, string? reason = null, string? code = null)
    {
        return new Shortcut<TMessageResult>(isAnswered: true, isDenied: false, result, reason, code);
    }

    /// <summary>
    ///     Denies the message when the refusal can only be decided at the shortcut stage.
    /// </summary>
    /// <param name="reason">Why the message is denied, written for a person.</param>
    /// <param name="code">A machine-readable code a refusal mapper can switch on, when the shortcut has one.</param>
    /// <returns>A shortcut that stops the pipeline and reports <see cref="MediationOutcome.Denied" />.</returns>
    /// <remarks>
    ///     A denial carries no result: a refusal does not owe the caller the value the main handler would have
    ///     produced, so the value a refused caller receives comes from a registered refusal mapper, exactly as for a
    ///     guard denial. Reach for it only when the decision needs the shortcut stage, such as an idempotency claim.
    /// </remarks>
    /// <exception cref="ArgumentException"><paramref name="reason" /> is <see langword="null" />, empty, or whitespace.</exception>
    public static Shortcut<TMessageResult> Deny(string reason, string? code = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new Shortcut<TMessageResult>(isAnswered: false, isDenied: true, result: default, reason, code);
    }

    /// <summary>
    ///     Determines whether two shortcuts are equal.
    /// </summary>
    /// <param name="left">The first shortcut.</param>
    /// <param name="right">The second shortcut.</param>
    /// <returns><see langword="true" /> when both carry the same answer.</returns>
    public static bool operator ==(Shortcut<TMessageResult> left, Shortcut<TMessageResult> right)
    {
        return left.Equals(right);
    }

    /// <summary>
    ///     Determines whether two shortcuts differ.
    /// </summary>
    /// <param name="left">The first shortcut.</param>
    /// <param name="right">The second shortcut.</param>
    /// <returns><see langword="true" /> when they carry different answers.</returns>
    public static bool operator !=(Shortcut<TMessageResult> left, Shortcut<TMessageResult> right)
    {
        return !left.Equals(right);
    }

    /// <inheritdoc />
    public bool Equals(Shortcut<TMessageResult> other)
    {
        return IsAnswered == other.IsAnswered
               && IsDenied == other.IsDenied
               && EqualityComparer<TMessageResult?>.Default.Equals(Result, other.Result)
               && string.Equals(Reason, other.Reason, StringComparison.Ordinal)
               && string.Equals(Code, other.Code, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is Shortcut<TMessageResult> other && Equals(other);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(IsAnswered, IsDenied, Result, Reason, Code);
    }

    /// <summary>
    ///     Converts this shortcut to the pipeline decision the stage runner acts on.
    /// </summary>
    /// <param name="decidedBy">The shortcut that produced this answer or denial, recorded so a misuse can be named.</param>
    /// <returns>
    ///     A decision carrying the result when the shortcut answered, a denial when it denied, otherwise
    ///     <see cref="PipelineDecision.Continue" />.
    /// </returns>
    internal PipelineDecision ToDecision(Type decidedBy)
    {
        if (IsDenied)
        {
            return PipelineDecision.Denied(Reason!, Code, decidedBy);
        }

        return IsAnswered
            ? PipelineDecision.Answered(Reason, Code, hasResult: true, Result, decidedBy)
            : PipelineDecision.Continue;
    }
}
