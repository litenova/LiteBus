using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Represents the outcome of parsing an inbound message into a strongly-typed parsed representation.
/// </summary>
/// <typeparam name="TParsed">The strongly-typed parsed payload produced when validation succeeds.</typeparam>
public abstract record ParseResult<TParsed>
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ParseResult{TParsed}" /> class.
    /// </summary>
    private ParseResult()
    {
    }

    /// <summary>
    ///     Indicates parsing succeeded and carries the parsed value.
    /// </summary>
    /// <param name="Value">The strongly-typed parsed value.</param>
    public sealed record Valid(TParsed Value) : ParseResult<TParsed>;

    /// <summary>
    ///     Indicates parsing failed and carries the validation failures.
    /// </summary>
    /// <param name="Failures">The non-empty validation failures reported during parsing.</param>
    public sealed record Invalid(IReadOnlyList<ValidationFailure> Failures) : ParseResult<TParsed>;
}
