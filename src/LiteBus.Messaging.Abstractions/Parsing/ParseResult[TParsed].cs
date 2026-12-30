using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Reports the outcome of parsing an inbound message, carrying the parsed value on success or every validation
///     failure on failure.
/// </summary>
/// <typeparam name="TParsed">The strongly-typed parsed payload produced when validation succeeds.</typeparam>
/// <remarks>
///     The hierarchy is closed to <c>Valid</c> and <c>Invalid</c>: match on the nested case to read the parsed value
///     or the failures. Create outcomes through <c>ParseResult.Valid</c> and <c>ParseResult.Invalid</c>.
/// </remarks>
public abstract record ParseResult<TParsed>
{
    private ParseResult()
    {
    }

    /// <summary>
    ///     Carries the parsed value when parsing succeeds.
    /// </summary>
    /// <param name="Value">The strongly-typed parsed value.</param>
    public sealed record Valid(TParsed Value) : ParseResult<TParsed>;

    /// <summary>
    ///     Carries the validation failures reported when parsing fails.
    /// </summary>
    /// <param name="Failures">The non-empty validation failures reported during parsing.</param>
    public sealed record Invalid(IReadOnlyList<ValidationFailure> Failures) : ParseResult<TParsed>;
}
