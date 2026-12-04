using System;
using System.Collections.Generic;
using System.Linq;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Provides factory methods for creating <see cref="ParseResult{TParsed}" /> values.
/// </summary>
public static class ParseResult
{
    /// <summary>
    ///     Creates a successful parse result carrying <paramref name="value" />.
    /// </summary>
    /// <typeparam name="TParsed">The strongly-typed parsed payload type.</typeparam>
    /// <param name="value">The parsed payload.</param>
    /// <returns>A valid parse result.</returns>
    public static ParseResult<TParsed>.Valid Valid<TParsed>(TParsed value)
    {
        return new ParseResult<TParsed>.Valid(value);
    }

    /// <summary>
    ///     Creates a failed parse result carrying the reported validation failures.
    /// </summary>
    /// <typeparam name="TParsed">The strongly-typed parsed payload type.</typeparam>
    /// <param name="failures">The validation failures collected while parsing.</param>
    /// <returns>An invalid parse result.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="failures" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">Thrown when <paramref name="failures" /> is empty.</exception>
    public static ParseResult<TParsed>.Invalid Invalid<TParsed>(IEnumerable<ValidationFailure> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);
        var list = failures as IReadOnlyList<ValidationFailure> ?? failures.ToList();

        if (list.Count == 0)
        {
            throw new ArgumentException("At least one validation failure is required.", nameof(failures));
        }

        return new ParseResult<TParsed>.Invalid(list);
    }

    /// <summary>
    ///     Creates a failed parse result carrying a single validation failure.
    /// </summary>
    /// <typeparam name="TParsed">The strongly-typed parsed payload type.</typeparam>
    /// <param name="message">The failure message.</param>
    /// <param name="member">The optional member name.</param>
    /// <param name="code">The optional machine-readable failure code.</param>
    /// <returns>An invalid parse result.</returns>
    public static ParseResult<TParsed>.Invalid Invalid<TParsed>(string message, string? member = null, string? code = null)
    {
        return new ParseResult<TParsed>.Invalid([new ValidationFailure(message, member, code)]);
    }
}
