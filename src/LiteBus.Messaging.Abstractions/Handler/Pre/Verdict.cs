using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Answer returned by a guard: the message may proceed, or it is denied with a reason and an optional code.
/// </summary>
/// <remarks>
///     <para>
///         <see cref="Allow" /> is the default, so a guard that permits the message returns it without allocating. A verdict never carries a result, so one guard contract fits every message. To return a failed result object instead of raising, register an
///         <c>IMessageRefusalMapper&lt;TMessage, TMessageResult&gt;</c>.
///     </para>
/// </remarks>
/// <example>
///     Deny a transfer above a threshold:
///     <code><![CDATA[
/// public Task<Verdict> DecideAsync(
///     TransferFunds message,
///     CancellationToken cancellationToken = default)
/// {
///     return Task.FromResult(message.Amount > Threshold
///         ? Verdict.Deny("transfers above the threshold need a second approver", code: "SECOND_APPROVER")
///         : Verdict.Allow);
/// }
///     ]]></code>
/// </example>
public readonly struct Verdict : IEquatable<Verdict>
{
    private Verdict(bool isDenied, string? reason, string? code)
    {
        IsDenied = isDenied;
        Reason = reason;
        Code = code;
    }

    /// <summary>
    ///     Gets the verdict that permits the message to proceed.
    /// </summary>
    /// <value>The default value, so returning it allocates nothing.</value>
    public static Verdict Allow => default;

    /// <summary>
    ///     Gets a value indicating whether the guard denied the message.
    /// </summary>
    /// <value><see langword="true" /> when the message is denied.</value>
    public bool IsDenied { get; }

    /// <summary>
    ///     Gets the reason for the denial.
    /// </summary>
    /// <value>The reason, which a denial always carries, or <see langword="null" /> when the message is permitted.</value>
    public string? Reason { get; }

    /// <summary>
    ///     Gets the code for the denial.
    /// </summary>
    /// <value>
    ///     The machine-readable code, or <see langword="null" /> when the guard supplied none. A refusal mapper switches
    ///     on this rather than parsing <see cref="Reason" />, which is prose written for a person.
    /// </value>
    public string? Code { get; }

    /// <summary>
    ///     Denies the message.
    /// </summary>
    /// <param name="reason">Why the message is denied, written for a person.</param>
    /// <param name="code">A machine-readable code a refusal mapper can switch on, when the guard has one.</param>
    /// <returns>A verdict that stops the pipeline and reports <see cref="MediationOutcome.Denied" />.</returns>
    /// <exception cref="ArgumentException"><paramref name="reason" /> is <see langword="null" />, empty, or whitespace.</exception>
    public static Verdict Deny(string reason, string? code = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        return new Verdict(isDenied: true, reason, code);
    }

    /// <summary>
    ///     Determines whether two verdicts are equal.
    /// </summary>
    /// <param name="left">The first verdict.</param>
    /// <param name="right">The second verdict.</param>
    /// <returns><see langword="true" /> when both carry the same decision.</returns>
    public static bool operator ==(Verdict left, Verdict right)
    {
        return left.Equals(right);
    }

    /// <summary>
    ///     Determines whether two verdicts differ.
    /// </summary>
    /// <param name="left">The first verdict.</param>
    /// <param name="right">The second verdict.</param>
    /// <returns><see langword="true" /> when they carry different decisions.</returns>
    public static bool operator !=(Verdict left, Verdict right)
    {
        return !left.Equals(right);
    }

    /// <inheritdoc />
    public bool Equals(Verdict other)
    {
        return IsDenied == other.IsDenied
               && string.Equals(Reason, other.Reason, StringComparison.Ordinal)
               && string.Equals(Code, other.Code, StringComparison.Ordinal);
    }

    /// <inheritdoc />
    public override bool Equals(object? obj)
    {
        return obj is Verdict other && Equals(other);
    }

    /// <inheritdoc />
    public override int GetHashCode()
    {
        return HashCode.Combine(IsDenied, Reason, Code);
    }

    /// <summary>
    ///     Converts this verdict to the pipeline decision the stage runner acts on.
    /// </summary>
    /// <param name="decidedBy">The guard that produced this verdict, recorded so a denial can be named.</param>
    /// <returns>
    ///     A decision that reports <see cref="MediationOutcome.Denied" /> when the guard denied, otherwise
    ///     <see cref="PipelineDecision.Continue" />.
    /// </returns>
    internal PipelineDecision ToDecision(Type decidedBy)
    {
        return IsDenied ? PipelineDecision.Denied(Reason!, Code, decidedBy) : PipelineDecision.Continue;
    }
}
