using System;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Adds the ASP.NET Core trace enrichment stage to a LiteBus composition.
/// </summary>
public static class AspNetCoreTraceEnrichmentExtensions
{
    /// <summary>
    ///     Adds <see cref="AspNetCoreTraceEnrichmentGuard{TMessage}" />, which copies the current request's trace
    ///     identifier and the mediation tenant onto every mediation so audit records and staged outbox envelopes carry
    ///     them.
    /// </summary>
    /// <param name="builder">The package-neutral LiteBus builder.</param>
    /// <returns>The current LiteBus builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     <para>
    ///         The guard runs as an open generic, so one call covers every message in the composition, whether it is
    ///         mediated from an HTTP request or from a background loop. An application no longer registers an
    ///         <c>IMessageGuard</c> of its own that reads <see cref="AmbientExecutionContext.Current" />.
    ///     </para>
    ///     <para>
    ///         The correlation identifier is the request's <c>HttpContext.TraceIdentifier</c>, with a version 7
    ///         identifier when the mediation runs outside a request. The tenant is the mediation's resolved
    ///         <see cref="ExecutionIdentity.TenantId" />, so register
    ///         <see cref="ExecutionIdentityServiceCollectionExtensions.AddLiteBusExecutionIdentity" /> to read it from the
    ///         request claims. A value another stage already supplied is left alone.
    ///     </para>
    ///     <para>
    ///         The composition registers the messaging module itself, as every module that depends on messaging does, so
    ///         call <c>AddMessaging</c> in the same composition. A repeated call adds the stage once.
    ///     </para>
    /// </remarks>
    /// <example>
    ///     <code><![CDATA[
    /// services.AddLiteBusExecutionIdentity();
    /// services.AddLiteBus(builder =>
    /// {
    ///     builder.AddMessaging(_ => { });
    ///     builder.AddAspNetCoreTraceEnrichment();
    ///     builder.AddCommands(commands => commands.RegisterFromAssembly(assembly));
    /// });
    /// ]]></code>
    /// </example>
    public static ILiteBusBuilder AddAspNetCoreTraceEnrichment(this ILiteBusBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (builder.Modules.Find<AspNetCoreTraceEnrichmentModule>() is null)
        {
            builder.Modules.Register(new AspNetCoreTraceEnrichmentModule());
        }

        return builder;
    }
}
