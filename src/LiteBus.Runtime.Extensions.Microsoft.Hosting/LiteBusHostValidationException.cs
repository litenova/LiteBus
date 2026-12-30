using System;
using System.Collections.Generic;

namespace LiteBus.Runtime.Extensions.Microsoft.Hosting;

/// <summary>
///     Thrown when a LiteBus host composition fails validation because one or more of its registrations cannot be built
///     or resolved.
/// </summary>
/// <remarks>
///     The <see cref="Failures" /> list holds one entry per problem, so a caller can report every composition mistake
///     from a single validation run instead of fixing them one at a time.
/// </remarks>
public sealed class LiteBusHostValidationException : Exception
{
    /// <summary>
    ///     Creates the exception thrown when host validation finds one or more failed registrations.
    /// </summary>
    /// <param name="failures">Descriptions of the registrations that failed validation.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="failures" /> is <see langword="null" />.
    /// </exception>
    public LiteBusHostValidationException(IReadOnlyList<string> failures)
        : base(BuildMessage(failures))
    {
        Failures = [.. failures];
    }

    /// <summary>
    ///     Creates the exception with an empty <see cref="Failures" /> list.
    /// </summary>
    public LiteBusHostValidationException()
    {
        Failures = [];
    }

    /// <summary>
    ///     Creates the exception with <paramref name="message" /> and an empty <see cref="Failures" /> list.
    /// </summary>
    /// <param name="message">Text describing the validation failure.</param>
    public LiteBusHostValidationException(string message)
        : base(message)
    {
        Failures = [];
    }

    /// <summary>
    ///     Creates the exception with <paramref name="message" />, <paramref name="innerException" /> as its cause,
    ///     and an empty <see cref="Failures" /> list.
    /// </summary>
    /// <param name="message">Text describing the validation failure.</param>
    /// <param name="innerException">The underlying exception that caused the validation failure.</param>
    public LiteBusHostValidationException(string message, Exception innerException)
        : base(message, innerException)
    {
        Failures = [];
    }

    /// <summary>
    ///     Descriptions of the registrations that failed validation.
    /// </summary>
    /// <value>One entry for every problem found during the validation run.</value>
    public IReadOnlyList<string> Failures { get; }

    private static string BuildMessage(IReadOnlyList<string> failures)
    {
        ArgumentNullException.ThrowIfNull(failures);

        var lines = new List<string>(failures.Count + 1)
        {
            $"The LiteBus host failed validation with {failures.Count} problem(s):"
        };
        lines.AddRange(failures);

        return string.Join(Environment.NewLine, lines);
    }
}
