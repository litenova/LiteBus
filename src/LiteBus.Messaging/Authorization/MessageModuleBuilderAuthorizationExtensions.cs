using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Authorization;
using LiteBus.Runtime.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Messaging.Authorization;

/// <summary>
///     Registers composable authorization policies on a <see cref="MessageModuleBuilder" />.
/// </summary>
public static class MessageModuleBuilderAuthorizationExtensions
{
    // Policy builder collected per messaging module builder, so repeated calls configure one set. One entry
    // covers every call for a builder and is dropped with the builder.
    private static readonly ConditionalWeakTable<MessageModuleBuilder, MessagePolicyBuilder> PolicyBuilders = new();

    /// <summary>
    ///     Registers the named policies, contributed conditions, and permission lookup the policy guard evaluates on every mediated message.
    /// </summary>
    /// <param name="builder">Messaging module builder receiving the registrations.</param>
    /// <param name="configure">Collects policies, conditions, and the permission lookup on a <see cref="MessagePolicyBuilder" />.</param>
    /// <returns>The current builder.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="configure" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     The guard is registered at configure time, so it covers messages registered later by the axis modules.
    ///     Policies, conditions, and the permission lookup register when the message module builds. The call is
    ///     additive: a repeated call configures the same <see cref="MessagePolicyBuilder" />, and the guard, build
    ///     step, and composition check register once, on the first call. A duplicate policy name fails, and a second
    ///     permission lookup or sign-in instant source naming another type fails. Composition fails for a declared
    ///     policy name that no call registered, naming every unknown name and the messages that use it.
    /// </remarks>
    /// <example>
    ///     <code><![CDATA[
    /// registry.AddMessaging(messaging => messaging.AddAuthorizationPolicies(policies => policies
    ///     .Add("vaults.open", MessagePolicy.All(MessagePolicy.SignedIn(), MessagePolicy.Permission("vaults.open")))
    ///     .AddCondition<BusinessHoursCondition>()
    ///     .UsePermissionLookup<RolePermissionLookup>()));
    ///
    /// // A second call, from another assembly, adds to the same set rather than replacing it.
    /// registry.AddMessaging(messaging => messaging.AddAuthorizationPolicies(policies => policies
    ///     .Add("vaults.seal", MessagePolicy.Permission("vaults.seal"))));
    /// ]]></code>
    /// </example>
    public static MessageModuleBuilder AddAuthorizationPolicies(
        this MessageModuleBuilder builder,
        Action<MessagePolicyBuilder> configure)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configure);

        if (PolicyBuilders.TryGetValue(builder, out var existing))
        {
            configure(existing);

            return builder;
        }

        var policies = new MessagePolicyBuilder();
        PolicyBuilders.Add(builder, policies);

        builder.Register(typeof(PolicyAuthorizationGuard<>));

        builder.ValidateComposition(ThrowOnUnknownPolicyNames);

        builder.AddBuildStep(configuration =>
        {
            ArgumentNullException.ThrowIfNull(configuration);

            configuration.DependencyRegistry.Register(new DependencyDescriptor(
                typeof(MessagePolicyRegistry),
                new MessagePolicyRegistry(policies.Policies)));

            foreach (var conditionType in policies.ConditionTypes)
            {
                configuration.DependencyRegistry.RegisterCollection(DependencyDescriptor.ForCollection(
                    typeof(IAuthorizationCondition),
                    conditionType));
            }

            foreach (var conditionType in policies.RegisteredConditionTypes)
            {
                configuration.DependencyRegistry.Register(new DependencyDescriptor(
                    conditionType,
                    conditionType,
                    InstanceLifetime.Scoped));
            }

            if (policies.PermissionLookupType is { } lookupType)
            {
                configuration.DependencyRegistry.Register(new DependencyDescriptor(
                    typeof(IPermissionLookup),
                    lookupType));
            }

            if (policies.SignInInstantSourceType is { } sourceType)
            {
                configuration.DependencyRegistry.Register(new DependencyDescriptor(
                    typeof(ISignInInstantSource),
                    sourceType));
            }
        });

        configure(policies);

        return builder;
    }

    /// <summary>
    ///     Fails composition when a message declares a policy name no <c>AddAuthorizationPolicies</c> call registered.
    /// </summary>
    /// <param name="model">Composition model holding every registered message and policy name.</param>
    /// <exception cref="LiteBusConfigurationException">
    ///     One or more messages declare a policy name the composition never registered.
    /// </exception>
    /// <remarks>
    ///     Raises at composition instead of raising <see cref="MessageFaultException" /> carrying
    ///     <see cref="AuthorizationPolicyRefusalCodes.UnknownPolicy" /> on every mediation. Registered names come
    ///     from the model the guard reads at mediation.
    /// </remarks>
    private static void ThrowOnUnknownPolicyNames(ICompositionModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        Dictionary<string, List<string>>? unknown = null;

        foreach (var entry in model.Messages)
        {
            if (!entry.Metadata.TryGet<AuthorizationDeclaration>(out var declaration)
                || declaration is not AuthorizedDeclaration authorized)
            {
                continue;
            }

            if (model.RegisteredPolicyNames.Contains(authorized.Policy))
            {
                continue;
            }

            unknown ??= new Dictionary<string, List<string>>(StringComparer.Ordinal);

            if (!unknown.TryGetValue(authorized.Policy, out var messages))
            {
                messages = [];
                unknown[authorized.Policy] = messages;
            }

            messages.Add(entry.MessageType.Name);
        }

        if (unknown is null)
        {
            return;
        }

        var names = new List<string>(unknown.Keys);
        names.Sort(StringComparer.Ordinal);

        var lines = new List<string>(names.Count);

        foreach (var name in names)
        {
            var messages = unknown[name];
            messages.Sort(StringComparer.Ordinal);
            lines.Add($"  '{name}' is declared by: {string.Join(", ", messages)}");
        }

        throw new LiteBusConfigurationException(
            "One or more messages declare authorization policies that no AddAuthorizationPolicies call registered:"
            + Environment.NewLine + string.Join(Environment.NewLine, lines));
    }
}
