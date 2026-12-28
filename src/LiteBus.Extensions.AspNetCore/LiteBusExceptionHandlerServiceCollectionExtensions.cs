using System;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Registers the LiteBus mediation exception handler with the ASP.NET Core service collection.
/// </summary>
public static class LiteBusExceptionHandlerServiceCollectionExtensions
{
    /// <summary>
    ///     Adds <see cref="LiteBusExceptionHandler" /> as the <see cref="IExceptionHandler" /> that maps mediation
    ///     refusals to problem responses.
    /// </summary>
    /// <param name="services">The application service collection to add the handler to.</param>
    /// <param name="configure">An optional callback that configures exception handler options.</param>
    /// <returns>The same service collection, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="services" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     Registers the configured <see cref="LiteBusExceptionHandlerOptions" /> as a singleton and the handler with
    ///     <c>AddExceptionHandler</c>, so <c>UseExceptionHandler</c> routes mediation exceptions through the refusal
    ///     catalog. The host may also call <c>AddProblemDetails</c> to customize the problem writer; when absent, the
    ///     handler writes the same shape directly. Seeds <see cref="RefusalProblemOptions" /> with the configured
    ///     unmapped-code policy when the application has not registered its own, so the result path in
    ///     <see cref="MediationResultHttpExtensions" /> answers unmapped codes with the same policy.
    /// </remarks>
    /// <example>
    ///     <code><![CDATA[
    /// services.AddLiteBusExceptionHandler();
    /// app.UseExceptionHandler();
    /// ]]></code>
    /// </example>
    public static IServiceCollection AddLiteBusExceptionHandler(
        this IServiceCollection services,
        Action<LiteBusExceptionHandlerOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(services);

        var options = new LiteBusExceptionHandlerOptions();
        configure?.Invoke(options);
        services.AddSingleton(options);
        services.TryAddSingleton(new RefusalProblemOptions
        {
            UnmappedRefusalCode = options.UnmappedRefusalCode,
            UnmappedValidationCode = options.UnmappedValidationCode
        });
        services.AddExceptionHandler<LiteBusExceptionHandler>();

        return services;
    }
}
