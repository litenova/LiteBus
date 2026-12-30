using System;
using LiteBus.Inbox.Abstractions;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Inbox.Dispatch;

/// <summary>
///     Registers <see cref="TransportInboxDispatcher" /> after <typeparamref name="TTransportModule" /> builds.
/// </summary>
/// <typeparam name="TTransportModule">The transport module that must build before the dispatcher.</typeparam>
public sealed class TransportInboxDispatchModule<TTransportModule> :
    IInboxDispatcherModule,
    IRequires<TTransportModule>
    where TTransportModule : class, IModule
{
    private readonly TransportInboxDispatcherOptions _options;

    /// <summary>
    ///     Creates a module that registers <see cref="TransportInboxDispatcher" /> with <paramref name="options" />.
    /// </summary>
    /// <param name="options">The dispatcher options configured by the application.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public TransportInboxDispatchModule(TransportInboxDispatcherOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(TransportInboxDispatcherOptions),
            _options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IInboxDispatcher),
            typeof(TransportInboxDispatcher)));
    }
}
