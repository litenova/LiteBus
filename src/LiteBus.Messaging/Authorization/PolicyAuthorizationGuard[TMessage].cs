using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Abstractions.Authorization;

namespace LiteBus.Messaging.Authorization;

/// <summary>
///     Guards a message by evaluating the registered authorization policy its declaration names.
/// </summary>
/// <typeparam name="TMessage">The message type this guard runs for.</typeparam>
/// <remarks>
///     Registered once as an open generic by <c>AddAuthorizationPolicies</c>, so it covers every message. A message
///     declaring <see cref="AuthorizedDeclaration" /> evaluates every registered
///     <see cref="IAuthorizationCondition" /> in registration order, then the policy registered under
///     <see cref="AuthorizedDeclaration.Policy" />; the first deny wins. An allow becomes <see cref="Verdict.Allow" />
///     and a denial becomes a denial verdict with the same code and reason. A condition or policy fault, and a policy
///     name no composition registered, raise <see cref="MessageFaultException" /> instead of returning a verdict.
///     An <see cref="AuthorizationExemptDeclaration" /> allows in the base guard; a message declaring nothing denies
///     with <see cref="DeclarationGuard{TMessage, AuthorizationDeclaration}.UndeclaredCode" />. The evaluation
///     context carries the ambient execution context. The guard runs at <see cref="HandlerPriorities.Authorization" />,
///     before the tenancy guard at <see cref="HandlerPriorities.Tenancy" />.
/// </remarks>
[HandlerPriority(HandlerPriorities.Authorization)]
public sealed class PolicyAuthorizationGuard<TMessage> : AuthorizationGuard<TMessage>
    where TMessage : notnull
{
    private readonly MessagePolicyRegistry _registry;

    private readonly IServiceProvider _services;

    /// <summary>
    ///     Creates a policy guard over the authorization declarations, named policies, and conditions resolved from the dispatch scope.
    /// </summary>
    /// <param name="metadataAccessor">Reads the authorization declaration for the message being mediated.</param>
    /// <param name="registry">Named policies the composition registered.</param>
    /// <param name="services">Dispatch scope the evaluation resolves conditions and ports from.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="metadataAccessor" />, <paramref name="registry" />, or <paramref name="services" /> is
    ///     <see langword="null" />.
    /// </exception>
    public PolicyAuthorizationGuard(
        IMessageMetadataAccessor metadataAccessor,
        MessagePolicyRegistry registry,
        IServiceProvider services)
        : base(metadataAccessor)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(services);

        _registry = registry;
        _services = services;
    }

#pragma warning disable CA1031 // An authorization condition or policy is application code at the mediation boundary; any failure it throws becomes a fault rather than a recoverable refusal.
    /// <inheritdoc />
    protected override async Task<Verdict> AuthorizeAsync(
        string policy,
        TMessage message,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(message);

        var execution = AmbientExecutionContext.GetCurrentOrDefault();

        // The messaging module registers the mediation clock in the dispatch scope, so the guard reads it from
        // there rather than defaulting to the system clock: a policy measuring a window must read the same clock
        // the mediation ran on. A scope built by hand without one keeps the system clock.
        var clock = _services.GetService(typeof(TimeProvider)) as TimeProvider ?? TimeProvider.System;

        var context = new AuthorizationContext(
            message,
            message.GetType(),
            CurrentIdentity,
            _services,
            clock,
            execution?.HandledAt ?? clock.GetUtcNow())
        {
            ExecutionContext = execution
        };

        foreach (var condition in ResolveConditions())
        {
            PolicyResult conditionResult;

            try
            {
                conditionResult = await condition.EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not MessageFaultException)
            {
                throw CreateFaultException(
                    context.MessageType,
                    new PolicyFault(
                        AuthorizationPolicyRefusalCodes.EvaluationFault,
                        $"The authorization condition '{condition.GetType().Name}' failed, so the policy cannot be evaluated.",
                        ex));
            }

            if (conditionResult is PolicyDeny conditionDeny)
            {
                return Verdict.Deny(conditionDeny.Reason, conditionDeny.Code);
            }

            if (conditionResult is PolicyFault conditionFault)
            {
                throw CreateFaultException(context.MessageType, conditionFault);
            }
        }

        if (!_registry.TryGetPolicy(policy, out var named))
        {
            throw new MessageFaultException(
                context.MessageType,
                AuthorizationPolicyRefusalCodes.UnknownPolicy,
                $"No authorization policy is registered under '{policy}'.");
        }

        PolicyResult result;

        try
        {
            result = await named.EvaluateAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not MessageFaultException)
        {
            throw CreateFaultException(
                context.MessageType,
                new PolicyFault(
                    AuthorizationPolicyRefusalCodes.EvaluationFault,
                    $"The authorization policy '{policy}' failed, so the message cannot be authorized.",
                    ex));
        }

        if (result is PolicyAllow)
        {
            return Verdict.Allow;
        }

        if (result is PolicyDeny deny)
        {
            return Verdict.Deny(deny.Reason, deny.Code);
        }

        var fault = (PolicyFault) result;

        throw CreateFaultException(context.MessageType, fault);
    }

#pragma warning restore CA1031

    private static MessageFaultException CreateFaultException(Type messageType, PolicyFault fault)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentNullException.ThrowIfNull(fault);

        return fault.Cause is null
            ? new MessageFaultException(messageType, fault.Code, fault.Reason)
            : new MessageFaultException(messageType, fault.Code, fault.Reason, fault.Cause);
    }

    /// <summary>
    ///     Resolves the registered authorization conditions from the dispatch scope.
    /// </summary>
    /// <returns>The registered conditions in registration order, or an empty list when there are none.</returns>
    /// <remarks>
    ///     The collection resolves first. A single condition registered directly against the service type counts as a
    ///     one-item collection.
    /// </remarks>
    private IAuthorizationCondition[] ResolveConditions()
    {
        if (_services.GetService(typeof(IEnumerable<IAuthorizationCondition>)) is IEnumerable<IAuthorizationCondition> conditions)
        {
            return conditions.ToArray();
        }

        if (_services.GetService(typeof(IAuthorizationCondition)) is IAuthorizationCondition condition)
        {
            return [condition];
        }

        return [];
    }
}
