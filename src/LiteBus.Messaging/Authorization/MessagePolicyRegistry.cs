using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Authorization;

namespace LiteBus.Messaging.Authorization;

/// <summary>
///     Named authorization policies registered by one composition, read by the policy guard at mediation time.
/// </summary>
/// <remarks>
///     Built once when the message module builds and registered as a singleton, so every mediation reads the same
///     names. Names compare ordinally; two names differing only by case are two policies.
/// </remarks>
public sealed class MessagePolicyRegistry
{
    private readonly Dictionary<string, MessagePolicy> _policies;

    /// <summary>
    ///     Creates a registry holding the named policies registered by one composition.
    /// </summary>
    /// <param name="policies">Named policies the composition registered.</param>
    /// <exception cref="ArgumentNullException"><paramref name="policies" /> is <see langword="null" />.</exception>
    internal MessagePolicyRegistry(IReadOnlyDictionary<string, MessagePolicy> policies)
    {
        ArgumentNullException.ThrowIfNull(policies);

        _policies = new Dictionary<string, MessagePolicy>(policies, StringComparer.Ordinal);
    }

    /// <summary>
    ///     Gets the policies registered under their names.
    /// </summary>
    public IReadOnlyDictionary<string, MessagePolicy> Policies => _policies;

    /// <summary>
    ///     Gets the registered policy names, compared ordinally.
    /// </summary>
    /// <remarks>
    ///     A composition check reads these names to prove every name an <see cref="AuthorizedDeclaration" /> carries
    ///     is registered.
    /// </remarks>
    public IReadOnlyCollection<string> PolicyNames => _policies.Keys;

    /// <summary>
    ///     Reads the policy registered under a name.
    /// </summary>
    /// <param name="name">Policy name the message declares.</param>
    /// <param name="policy">Registered policy, or <see langword="null" /> when no policy carries the name.</param>
    /// <returns><see langword="true" /> when a policy is registered under <paramref name="name" />; otherwise <see langword="false" />.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="name" /> is <see langword="null" />.</exception>
    public bool TryGetPolicy(string name, [NotNullWhen(true)] out MessagePolicy? policy)
    {
        ArgumentNullException.ThrowIfNull(name);

        return _policies.TryGetValue(name, out policy);
    }
}
