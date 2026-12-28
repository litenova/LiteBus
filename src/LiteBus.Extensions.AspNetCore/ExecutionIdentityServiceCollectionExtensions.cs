using System;
using LiteBus.Messaging.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Registers LiteBus execution identity resolution with the ASP.NET Core service collection.
/// </summary>
public static class ExecutionIdentityServiceCollectionExtensions
{
    /// <summary>
    ///     Adds <see cref="HttpContextExecutionIdentityProvider" /> as the <see cref="IExecutionIdentityProvider" />
    ///     the mediator reads when a mediation carries no explicit identity.
    /// </summary>
    /// <param name="services">The application service collection to add the provider to.</param>
    /// <param name="configure">An optional callback that configures execution identity options.</param>
    /// <returns>The same service collection, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">
    ///     The configured <see cref="ExecutionIdentityOptions.TenantClaimTypes" /> is empty or names a blank claim type.
    /// </exception>
    /// <remarks>
    ///     Registers the HTTP context accessor, the configured <see cref="ExecutionIdentityOptions" /> as a
    ///     singleton, and the provider as scoped, so each request resolves the identity of its own principal. The
    ///     provider reads the principal from <c>HttpContext.User</c> and the tenant from the first claim type named
    ///     by <see cref="ExecutionIdentityOptions.TenantClaimTypes" /> that carries a non-blank value, so it works
    ///     when the mediator resolves it outside the request scope.
    /// </remarks>
    /// <example>
    ///     <code><![CDATA[
    /// services.AddLiteBusExecutionIdentity(options =>
    /// {
    ///     options.TenantClaimTypes = ["session_tenant", "tenant_id"];
    /// });
    /// ]]></code>
    /// </example>
    public static IServiceCollection AddLiteBusExecutionIdentity(
        this IServiceCollection services,
        Action<ExecutionIdentityOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new ExecutionIdentityOptions();
        configure?.Invoke(options);
        options.Validate();

        services.AddHttpContextAccessor();
        services.AddSingleton(options);
        services.AddScoped<IExecutionIdentityProvider, HttpContextExecutionIdentityProvider>();

        return services;
    }
}
