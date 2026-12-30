using System;
using System.Linq;
using LiteBus.Events;
using LiteBus.Messaging;
using LiteBus.Outbox;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Outbox.Dispatch.InProcess;

/// <summary>
///     Module that registers <see cref="EventOutboxDispatcher" /> as <see cref="IOutboxDispatcher" />.
/// </summary>
/// <remarks>
///     Register this module through <see cref="OutboxModuleBuilderEventDispatchExtensions.UseInProcessDispatch" />
///     inside
///     <c>AddOutboxModule</c> after <c>AddEventModule</c>. The outbox module supplies contract registration and the
///     event module supplies <c>IEventMediator</c> from <c>LiteBus.Events.Abstractions</c>.
/// </remarks>
public sealed class EventOutboxDispatchModule :
    IOutboxDispatcherModule,
    IRequires<OutboxModule>,
    IRequires<EventModule>
{
    private readonly InProcessOutboxDispatchOptions _options;

    /// <summary>
    ///     Creates an <see cref="EventOutboxDispatchModule" /> with default <see cref="InProcessOutboxDispatchOptions" />.
    /// </summary>
    public EventOutboxDispatchModule()
        : this(new InProcessOutboxDispatchOptions())
    {
    }

    /// <summary>
    ///     Creates an <see cref="EventOutboxDispatchModule" /> from the supplied dispatch <paramref name="options" />.
    /// </summary>
    /// <param name="options">Dispatch options applied to every published message.</param>
    /// <exception cref="ArgumentNullException"><paramref name="options" /> is <see langword="null" />.</exception>
    public EventOutboxDispatchModule(InProcessOutboxDispatchOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
    }

    /// <inheritdoc />
    public void Build(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(InProcessOutboxDispatchOptions),
            _options));

        configuration.DependencyRegistry.Register(new DependencyDescriptor(
            typeof(IOutboxDispatcher),
            typeof(EventOutboxDispatcher)));

        configuration.RegisterStartupTask(typeof(InProcessOutboxMissingHandlerWarningStartupTask));

        if (!_options.RequireHandler)
        {
            configuration.GetOrCreateContext(() => new LiteBusCompositionSummary())
                .RecordRelaxedSafeguard(
                    "outbox in-process dispatch marks envelopes with no handler as published ("
                    + (_options.MissingHandlerReason ?? "no reason recorded")
                    + ")");
        }
    }
}
