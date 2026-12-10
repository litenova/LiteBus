using System;
using System.Runtime.CompilerServices;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Holds;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Messaging;

/// <summary>
///     Provides the <see cref="MessageModuleBuilder" /> extension that registers declarative pipeline holds.
/// </summary>
public static class MessageModuleBuilderHoldsExtensions
{
    /// <summary>
    ///     The builders that already registered holds, so a repeated call configures nothing twice.
    /// </summary>
    private static readonly ConditionalWeakTable<MessageModuleBuilder, object> RegisteredBuilders = new();

    /// <summary>
    ///     The marker stored for each builder in <see cref="RegisteredBuilders" />.
    /// </summary>
    private static readonly object RegisteredMarker = new();

    /// <summary>
    ///     Registers the pipeline hold pre-handler, the hold release completion handler, and the in-process hold
    ///     provider, so messages declaring <see cref="HoldDeclaration" /> acquire holds before their handler runs.
    /// </summary>
    /// <param name="builder">The messaging module builder receiving the registrations.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     <para>
    ///         The pre-handler is registered once as an open generic, so one call covers every message: a message
    ///         declaring holds acquires them at <see cref="HandlerPriorities.HoldAcquire" />, after validation,
    ///         authorization, idempotency, audit setup, and timestamp stamping, and a message declaring none reaches
    ///         its handler unchanged. The release completion handler runs at
    ///         <see cref="HandlerPriorities.HoldRelease" />, strictly after the unit of work finished.
    ///     </para>
    ///     <para>
    ///         The call also registers the in-process hold provider as the LiteBus default for the
    ///         <see cref="IHoldProvider" /> port and maps the default hold conflict code to a retryable conflict
    ///         refusal, so a patience timeout ends the mediation as a conflict carrying
    ///         <see cref="HoldDeclaration.DefaultConflictRefusalCode" />. A declaration naming a custom conflict
    ///         code needs its own <c>Refusals.Map</c> entry to the conflict kind for transports to answer it as one.
    ///         An application replacing the provider registers its own <see cref="IHoldProvider" /> over this default.
    ///     </para>
    ///     <para>
    ///         The call is idempotent: a repeated call returns the same builder without registering anything twice.
    ///     </para>
    /// </remarks>
    /// <example>
    ///     <code><![CDATA[
    /// registry.AddMessaging(messaging => messaging.UseHolds());
    /// ]]></code>
    /// </example>
    public static MessageModuleBuilder UseHolds(this MessageModuleBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (RegisteredBuilders.TryGetValue(builder, out _))
        {
            return builder;
        }

        RegisteredBuilders.Add(builder, RegisteredMarker);

        builder.Register(typeof(HoldPreHandler<>));
        builder.Register(typeof(HoldReleaseCompletionHandler<>));
        builder.UseFaultRefusalClassifier<HoldConflictRefusalClassifier>();
        builder.Refusals.Map(
            HoldDeclaration.DefaultConflictRefusalCode,
            RefusalKind.Conflict,
            "Pipeline hold conflict",
            retryable: true);

        builder.AddBuildStep(RegisterHoldPorts);

        return builder;
    }

    /// <summary>
    ///     Registers the in-process hold provider as the LiteBus default for the hold port.
    /// </summary>
    /// <param name="configuration">The module configuration receiving the registrations.</param>
    /// <remarks>
    ///     Registered as a singleton default port: the provider is stateless apart from its keyed gates, and the
    ///     composition model reports it as the port implementation until an application replaces it.
    /// </remarks>
    private static void RegisterHoldPorts(IModuleConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        configuration.DependencyRegistry.Register(DependencyDescriptor.ForDefaultPort(
            typeof(IHoldProvider),
            typeof(InProcessHoldProvider),
            InstanceLifetime.Singleton));
    }
}
