using System;
using System.Runtime.CompilerServices;
using LiteBus.Messaging.Abstractions.Tenancy;
using LiteBus.Messaging.Tenancy;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Messaging;

/// <summary>
///     Registers tenancy validation and the tenancy guard on a <see cref="MessageModuleBuilder" />.
/// </summary>
public static class MessageModuleBuilderTenancyExtensions
{
    // Tenancy options collected per messaging module builder, so repeated calls configure one set. One entry covers
    // every call for a builder and is dropped with the builder.
    private static readonly ConditionalWeakTable<MessageModuleBuilder, TenancyOptions> TenancyOptionsByBuilder = new();

    /// <summary>
    ///     Registers the tenancy guard so every mediated message is checked against its declared tenancy position.
    /// </summary>
    /// <param name="builder">The messaging module builder.</param>
    /// <param name="configure">
    ///     Collects tenant validation on a <see cref="TenancyOptions" />, or <see langword="null" /> to accept every
    ///     non-blank tenant.
    /// </param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    /// <remarks>
    ///     The guard runs as an open generic: a message declaring a required tenant is denied without one, a message
    ///     declaring a cross-tenant or tenantless position is allowed, and a message declaring no position is allowed.
    ///     Pair this with <c>RequireDeclaration&lt;TenancyDeclaration&gt;()</c> so composition fails for a message that
    ///     states no position. The call also registers the tenant identifier validator and the default tenant metadata
    ///     provider; the <c>litebus.tenancy.metadata</c> probe reports which provider answers. The call is additive:
    ///     a repeated call configures the same <see cref="TenancyOptions" />, registered once on the first call.
    ///     Repeating the same validator is a no-op; a different one fails composition naming both.
    /// </remarks>
    /// <example>
    ///     <code><![CDATA[
    /// registry.AddMessaging(messaging => messaging
    ///     .UseTenancy(tenancy => tenancy
    ///         .ValidateTenant(tenantId => Guid.TryParse(tenantId, out _)))
    ///     .RequireDeclaration<TenancyDeclaration>());
    /// ]]></code>
    /// </example>
    public static MessageModuleBuilder UseTenancy(this MessageModuleBuilder builder, Action<TenancyOptions>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(builder);

        if (!TenancyOptionsByBuilder.TryGetValue(builder, out var options))
        {
            options = new TenancyOptions();
            TenancyOptionsByBuilder.Add(builder, options);

            builder.Register(typeof(TenancyGuard<>));
            builder.AddBuildStep(configuration => RegisterTenancy(configuration, options));
        }

        configure?.Invoke(options);

        return builder;
    }

    /// <summary>
    ///     Registers the configured tenant validator, the default tenant metadata provider, and the tenancy probe.
    /// </summary>
    /// <param name="configuration">The module configuration receiving the registrations.</param>
    /// <param name="options">The tenancy options the composition collected.</param>
    /// <remarks>
    ///     The validator answers one question for the guard, tenant policies, and tenant sources, so one
    ///     implementation covers every path that accepts a tenant. A pre-created validator is shared by
    ///     construction; a validator type resolves per scope, which is what an implementation with dependencies
    ///     needs. The stateless defaults are singletons.
    /// </remarks>
    private static void RegisterTenancy(IModuleConfiguration configuration, TenancyOptions options)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(options);

        if (options.ValidatorPredicate is { } predicate)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ITenantIdentifierValidator),
                new PredicateTenantIdentifierValidator(predicate)));
        }
        else if (options.ValidatorInstance is { } instance)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ITenantIdentifierValidator),
                instance));
        }
        else if (options.ValidatorType is { } validatorType)
        {
            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(ITenantIdentifierValidator),
                validatorType,
                InstanceLifetime.Transient));
        }
        else
        {
            configuration.DependencyRegistry.Register(DependencyDescriptor.ForDefaultPort(
                typeof(ITenantIdentifierValidator),
                typeof(DefaultTenantIdentifierValidator),
                InstanceLifetime.Singleton));
        }

        configuration.DependencyRegistry.Register(DependencyDescriptor.ForDefaultPort(
            typeof(ITenantMetadataProvider),
            typeof(DefaultTenantMetadataProvider),
            InstanceLifetime.Singleton));
        configuration.RegisterDiagnosticCheck(
            typeof(TenantMetadataDiagnosticCheck),
            TenantMetadataDiagnosticCheck.CheckName);
    }
}
