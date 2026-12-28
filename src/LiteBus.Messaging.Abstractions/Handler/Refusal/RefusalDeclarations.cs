using System;
using System.Collections.Generic;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     The refusal codes one message declares it can produce.
/// </summary>
/// <remarks>
///     <para>
///         One metadata value holds every refusal code one message declares, because metadata is keyed by value type and a message may refuse for several reasons.
///     </para>
///     <para>
///         Declare codes with <see cref="IMessageDeclarations.Refusals" />. At composition, every message declaration is harvested into the refusal catalog. Declaring the same code twice with an equal kind, title, and retryability keeps the first declaration. Declaring it with a different meaning throws.
///     </para>
/// </remarks>
public sealed class RefusalDeclarations
{
    private const string PrefixSuffix = ".*";

    private readonly Dictionary<string, RefusalDeclaration> _byCode;

    /// <summary>
    ///     Stores one declaration per refusal code. Duplicate codes with equal meaning keep the first declaration.
    /// </summary>
    /// <param name="declarations">The refusal codes the message declares.</param>
    /// <exception cref="ArgumentNullException"><paramref name="declarations" /> is <see langword="null" />, or contains a <see langword="null" /> element.</exception>
    /// <exception cref="ArgumentException">
    ///     A declaration carries a blank code or title, a malformed pattern, or a code another declaration in the
    ///     same value already describes differently.
    /// </exception>
    public RefusalDeclarations(IEnumerable<RefusalDeclaration> declarations)
    {
        ArgumentNullException.ThrowIfNull(declarations);

        _byCode = new Dictionary<string, RefusalDeclaration>(StringComparer.Ordinal);

        foreach (var declaration in declarations)
        {
            ArgumentNullException.ThrowIfNull(declaration);
            Validate(declaration);

            if (_byCode.TryGetValue(declaration.Code, out var existing))
            {
                if (existing.Equals(declaration))
                {
                    continue;
                }

                throw new ArgumentException(
                    $"The refusal code '{declaration.Code}' is declared twice with different meanings. Declare it once.",
                    nameof(declarations));
            }

            _byCode.Add(declaration.Code, declaration);
        }
    }

    /// <summary>
    ///     Gets every refusal code the message declares.
    /// </summary>
    /// <value>The declarations stored for the message, one per code.</value>
    public IReadOnlyCollection<RefusalDeclaration> Values => _byCode.Values;

    private static void Validate(RefusalDeclaration declaration)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(declaration.Code);
        ArgumentNullException.ThrowIfNull(declaration.Kind);
        ArgumentException.ThrowIfNullOrWhiteSpace(declaration.Title);

        if (declaration.Code.Contains('*') && !IsPrefixPattern(declaration.Code))
        {
            throw new ArgumentException(
                "A refusal code containing '*' must end with '.*' and name a non-empty prefix, such as 'authorization.*'.",
                nameof(declaration));
        }
    }

    private static bool IsPrefixPattern(string code)
    {
        return code.EndsWith(PrefixSuffix, StringComparison.Ordinal) && code.Length > PrefixSuffix.Length;
    }
}
