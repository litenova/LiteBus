using System;
using LiteBus.Messaging.Abstractions;
using Microsoft.AspNetCore.Http;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Resolves the LiteBus execution identity from the current HTTP request principal.
/// </summary>
/// <remarks>
///     Reads <c>HttpContext.User</c> as the calling principal and the tenant from the first claim type named by
///     <see cref="ExecutionIdentityOptions.TenantClaimTypes" /> that carries a non-blank value. When no HTTP context
///     is available, the identity is <see cref="ExecutionIdentity.Anonymous" />. The principal passes through
///     unfiltered, including a transient sign-in principal, and is never persisted; only the tenant travels onto
///     durable envelopes. Endpoints that must not attribute work to a transient principal pass an explicit identity
///     on the mediation settings instead.
/// </remarks>
/// <example>
///     Pass an explicit identity for a mediation started from a sign-in callback endpoint:
///     <code><![CDATA[
/// await commandMediator.SendAsync(
///     command,
///     new CommandMediationSettings { Identity = ExecutionIdentity.Anonymous }).ConfigureAwait(false);
/// ]]></code>
/// </example>
public sealed class HttpContextExecutionIdentityProvider : IExecutionIdentityProvider
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    private readonly ExecutionIdentityOptions _options;

    /// <summary>
    ///     Creates a provider that resolves identity from the current HTTP request.
    /// </summary>
    /// <param name="httpContextAccessor">Accessor for the current HTTP context.</param>
    /// <param name="options">Names the claims that carry the tenant identifier, in the order they are tried.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="httpContextAccessor" /> or <paramref name="options" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="options" /> names no tenant claim type, or names a blank claim type.
    /// </exception>
    public HttpContextExecutionIdentityProvider(
        IHttpContextAccessor httpContextAccessor,
        ExecutionIdentityOptions options)
    {
        ArgumentNullException.ThrowIfNull(httpContextAccessor);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        _httpContextAccessor = httpContextAccessor;
        _options = options;
    }

    /// <inheritdoc />
    public ExecutionIdentity GetCurrentIdentity()
    {
        var user = _httpContextAccessor.HttpContext?.User;

        if (user is null)
        {
            return ExecutionIdentity.Anonymous;
        }

        string? tenantId = null;

        foreach (var claimType in _options.TenantClaimTypes)
        {
            var value = user.FindFirst(claimType)?.Value;

            if (!string.IsNullOrWhiteSpace(value))
            {
                tenantId = value;
                break;
            }
        }

        return ExecutionIdentity.For(user, tenantId);
    }
}
