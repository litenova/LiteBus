using System;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions;
using Microsoft.AspNetCore.Http;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Registers the ASP.NET Core trace enrichment guard with the messaging pipeline and registers the HTTP context
///     accessor it reads.
/// </summary>
/// <remarks>
///     <para>
///         The module declares <see cref="IRequires{TModule}" /> for <see cref="MessageModule" />, so the message registry
///         already exists when the module builds and the guard can be added to it.
///     </para>
///     <para>
///         The registry receives the guard by its open definition, which closes it over every message type already
///         registered and over every one registered later. The container receives the same open definition and
///         resolves a closed guard from it, so a closure the registry adds after the container is built still resolves.
///     </para>
///     <para>
///         The HTTP context accessor is registered as a LiteBus default port, so an application that already called
///         <c>AddHttpContextAccessor</c> keeps the instance that call registered and this module adds nothing.
///     </para>
/// </remarks>
internal sealed class AspNetCoreTraceEnrichmentModule : IModule, IRequires<MessageModule>
{
    /// <inheritdoc />
    /// <exception cref="ArgumentNullException"><paramref name="configuration" /> is <see langword="null" />.</exception>
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.Register(DependencyDescriptor.ForDefaultPort(
            typeof(IHttpContextAccessor),
            typeof(HttpContextAccessor),
            InstanceLifetime.Singleton));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(AspNetCoreTraceEnrichmentGuard<>),
            typeof(AspNetCoreTraceEnrichmentGuard<>),
            InstanceLifetime.Scoped));

        configuration.GetContext<IMessageRegistry>().Register(typeof(AspNetCoreTraceEnrichmentGuard<>));
    }
}
