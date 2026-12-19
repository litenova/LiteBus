using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Auditing.Abstractions;

namespace LiteBus.Auditing.Recording;

/// <summary>
///     Turns the end of a mediation into an audit record and hands it to the configured trail.
/// </summary>
/// <remarks>
///     <para>
///         This is the piece that makes the audit trail complete rather than a changelog. It runs at the completion
///         stage, which observes every ending, so a refusal and a failure leave a record just as a success does.
///     </para>
///     <para>
///         It reads the constant half of the record from the message's <see cref="AuditDeclaration" />, resolved once at
///         registration from an attribute or a definition. It reads the variable half from <see cref="IAuditScope" />,
///         which the handler populated while it ran, falling back to the declaration's selectors where the scope is
///         silent and the value can be read off the message itself. Where the value can be read off the result of a
///         successful mediation, the declaration's result selectors supply it instead, evaluated only when the
///         mediation succeeded or was answered and produced a result.
///     </para>
///     <para>
///         Inside a command batch, the record is added to the batch's <see cref="AuditRecordBuffer" /> instead of being
///         written to the trail: the batch placed the buffer in the execution-context items under
///         <see cref="AuditRecordBuffer.ItemKey" />, and flushes it before its single commit, or rewritten after a
///         rollback. Outside a batch the record is written straight through to the trail.
///     </para>
/// </remarks>
internal sealed class AuditRecordWriter : IAuditRecordWriter
{
    /// <summary>
    ///     Resolves who the action is attributed to, or null when the application registered no resolver.
    /// </summary>
    private readonly IAuditActorResolver? _actorResolver;

    /// <summary>
    ///     Classifies the mediation outcome in audit vocabulary.
    /// </summary>
    private readonly IAuditOutcomeMapper _outcomeMapper;

    /// <summary>
    ///     Resolves message descriptors so the audit declaration can be read without per-dispatch reflection.
    /// </summary>
    private readonly IMessageRegistry _registry;

    /// <summary>
    ///     Supplies the time written to the record.
    /// </summary>
    private readonly TimeProvider _timeProvider;

    /// <summary>
    ///     Receives the produced records.
    /// </summary>
    private readonly IAuditTrail _trail;

    /// <summary>
    ///     The mediation's scope, handed to the record mapper through the mapping context, or <see langword="null" />.
    /// </summary>
    private readonly IServiceProvider? _services;

    /// <summary>
    ///     Gets the guard that applies the composition's policy when a record cannot be written, or
    ///     <see langword="null" /> to let a failed write propagate.
    /// </summary>
    private readonly AuditRecordWriteGuard? _guard;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AuditRecordWriter" /> class.
    /// </summary>
    /// <param name="trail">The trail that receives produced records.</param>
    /// <param name="registry">The message registry supplying declarative metadata.</param>
    /// <param name="outcomeMapper">The mapper that classifies the mediation outcome.</param>
    /// <param name="timeProvider">The time source for the record timestamp.</param>
    /// <param name="actorResolver">
    ///     The resolver that says who acted, or <see langword="null" /> when the application registered none. A trail
    ///     with no actor is still written, because a record naming nobody is more useful than no record at all, and
    ///     the <c>litebus.audit.trail</c> probe reports the gap at startup.
    /// </param>
    /// <param name="services">
    ///     The mediation's scope, which the record mapper of an audit store resolves services from, or
    ///     <see langword="null" /> to map with the store trail's own scope.
    /// </param>
    /// <param name="guard">
    ///     The guard that applies the composition's policy when a record cannot be written, or
    ///     <see langword="null" /> to let a failed write propagate.
    /// </param>
    public AuditRecordWriter(
        IAuditTrail trail,
        IMessageRegistry registry,
        IAuditOutcomeMapper outcomeMapper,
        TimeProvider timeProvider,
        IAuditActorResolver? actorResolver = null,
        IServiceProvider? services = null,
        AuditRecordWriteGuard? guard = null)
    {
        ArgumentNullException.ThrowIfNull(trail);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(outcomeMapper);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _trail = trail;
        _registry = registry;
        _outcomeMapper = outcomeMapper;
        _timeProvider = timeProvider;
        _actorResolver = actorResolver;
        _services = services;
        _guard = guard;
    }

    /// <inheritdoc />
    public async Task WriteAsync(MessageCompletionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);

        var messageType = context.Message.GetType();

        if (ResolveDeclaration(messageType) is not AuditedDeclaration declaration)
        {
            return;
        }

        var scope = AmbientAuditScope.Find();
        var outcome = _outcomeMapper.Map(context);
        var reason = NonBlankOrNull(scope?.Reason)
            ?? NonBlankOrNull(context.Reason)
            ?? ResolveResultSelector(declaration.ResultReasonSelector, context)
            ?? ResolveSelector(declaration.ReasonSelector, context.Message);

        if (declaration.ReasonRequired && outcome == AuditOutcome.Succeeded && string.IsNullOrWhiteSpace(reason))
        {
            throw new AuditReasonMissingException(declaration.Action, messageType);
        }

        var targetId = NonBlankOrNull(scope?.TargetId)
            ?? ResolveResultSelector(declaration.ResultTargetSelector, context)
            ?? ResolveSelector(declaration.TargetSelector, context.Message);
        var properties = ResolveProperties(declaration, context, scope);

        var record = new AuditRecord
        {
            Id = Guid.CreateVersion7(),
            Origin = AuditRecordOrigin.Mediation,
            Action = declaration.Action,
            Actor = ResolveActor(context, scope),
            Outcome = outcome,
            OccurredAt = _timeProvider.GetUtcNow(),
            Duration = context.Duration,
            Category = declaration.Category,
            TargetKind = declaration.TargetKind,
            TargetId = targetId,
            Reason = reason,
            FailureCode = _outcomeMapper.MapFailureCode(context),
            MessageType = messageType.FullName,
            CorrelationId = ReadTraceItem(MessageTraceContextKeys.CorrelationId),
            TenantId = ReadTraceItem(MessageTraceContextKeys.TenantId),
            Properties = properties
        };

        var mapping = _services is null
            ? null
            : AuditMappingScope.ForMediation(context, _services, _timeProvider);
        var buffer = FindBatchBuffer();

        if (buffer is not null)
        {
            buffer.Add(record, mapping);
            return;
        }

        if (_guard is null)
        {
            await WriteToTrailAsync(record, mapping, cancellationToken).ConfigureAwait(false);
            return;
        }

        await _guard.WriteAsync(
                record,
                messageType,
                token => WriteToTrailAsync(record, mapping, token),
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    ///     Hands a record to the trail inside its mediation's mapping scope.
    /// </summary>
    /// <param name="record">The record to write.</param>
    /// <param name="mapping">The mapping context the trail's mapper reads, or <see langword="null" />.</param>
    /// <param name="cancellationToken">The token that cancels the write.</param>
    /// <returns>A task that completes when the trail has the record.</returns>
    private async Task WriteToTrailAsync(AuditRecord record, AuditMappingContext? mapping, CancellationToken cancellationToken)
    {
        if (mapping is null)
        {
            await _trail.WriteAsync(record, cancellationToken).ConfigureAwait(false);
            return;
        }

        using (AuditMappingScope.Enter(mapping))
        {
            await _trail.WriteAsync(record, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    ///     Resolves who the action is attributed to.
    /// </summary>
    /// <param name="context">How the mediation ended, carrying the message and the identity the resolver reads.</param>
    /// <param name="scope">The scope state the handler pushed, when it pushed any.</param>
    /// <returns>The actor, or <see langword="null" /> when nothing established one.</returns>
    /// <remarks>
    ///     The handler wins over the resolver. A resolver states the rule that holds for every message, and a handler
    ///     that called <see cref="IAuditScope.WithActor" /> knows something the rule does not, so overriding is the
    ///     only precedence that makes the call worth having. A resolver that throws is not caught here: an attribution
    ///     bug that silently produces unattributed evidence is worse than a failed mediation. When the application
    ///     registered no resolver, the principal carried on the completion identity supplies the actor.
    /// </remarks>
    private AuditActor? ResolveActor(MessageCompletionContext context, AuditScopeState? scope)
    {
        if (scope?.Actor is AuditActor scoped)
        {
            return scoped;
        }

        if (_actorResolver is not null)
        {
            return _actorResolver.Resolve(context);
        }

        return ResolveActorFromPrincipal(context.Identity);
    }

    /// <summary>
    ///     Resolves the actor from the principal carried on the completion identity.
    /// </summary>
    /// <param name="identity">The identity the mediation ran for, copied onto the completion context.</param>
    /// <returns>The actor, or <see langword="null" /> when no principal or no usable identifier claim is present.</returns>
    /// <remarks>
    ///     The principal is read from the completion context identity, which the pipeline copied from the mediation
    ///     execution context, rather than from ambient state. Only an authenticated principal attributes a user: a
    ///     principal whose identity is not authenticated may carry claims that no authentication scheme established,
    ///     so attributing them would put an unverified identity into evidence. The identifier is read from the
    ///     <see cref="ClaimTypes.NameIdentifier" /> claim, falling back to the <c>sub</c> claim, and reported as
    ///     <see cref="AuditActor.User" /> with the display name read from the <see cref="ClaimTypes.Name" /> claim.
    ///     This fallback applies only when the application registered no <see cref="IAuditActorResolver" />: an
    ///     explicit resolver states the attribution rule, and a principal-derived actor must not silently replace an
    ///     attribution the resolver deliberately left absent.
    /// </remarks>
    private static AuditActor? ResolveActorFromPrincipal(ExecutionIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);

        var principal = identity.Principal;

        if (principal is null || principal.Identity?.IsAuthenticated is not true)
        {
            return null;
        }

        var id = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (string.IsNullOrWhiteSpace(id))
        {
            id = principal.FindFirst("sub")?.Value;
        }

        if (string.IsNullOrWhiteSpace(id))
        {
            return null;
        }

        var actor = AuditActor.User(id);
        var displayName = principal.FindFirst(ClaimTypes.Name)?.Value;

        return string.IsNullOrWhiteSpace(displayName) ? actor : actor with { DisplayName = displayName };
    }

    /// <summary>
    ///     Reads a declared value off the message, treating a missing or blank result as no value.
    /// </summary>
    /// <param name="selector">The declared projection, or <see langword="null" /> when the message declares none.</param>
    /// <param name="message">The message the selector reads.</param>
    /// <returns>The selected value, or <see langword="null" /> when the message carries none.</returns>
    /// <remarks>
    ///     A selector that throws is not caught here, for the same reason a throwing
    ///     <see cref="IAuditActorResolver" /> is not: a projection bug that silently produces evidence without its
    ///     target or justification is worse than a failed mediation. The scope and, for the reason, the pipeline
    ///     decision are consulted first, so the selector runs only when both are silent, and its exception fails the
    ///     record write the way any other writer failure does.
    /// </remarks>
    private static string? ResolveSelector(Func<object, string?>? selector, object message)
    {
        if (selector is null)
        {
            return null;
        }

        var selected = selector(message);
        return string.IsNullOrWhiteSpace(selected) ? null : selected;
    }

    /// <summary>
    ///     Reads a declared value off the message and the mediation result, treating a missing or blank result as
    ///     no value.
    /// </summary>
    /// <param name="selector">The declared projection, or <see langword="null" /> when the message declares none.</param>
    /// <param name="context">How the mediation ended, carrying the message and the result the selector reads.</param>
    /// <returns>The selected value, or <see langword="null" /> when the result carries none.</returns>
    /// <remarks>
    ///     The selector runs only when the mediation succeeded or was answered and produced a result, so a refused
    ///     or faulted mediation never reads a value off a result it does not have. A selector that throws is not
    ///     caught here, for the same reason <see cref="ResolveSelector" /> does not catch: a projection bug that
    ///     silently produces evidence without its target or justification is worse than a failed mediation.
    /// </remarks>
    private static string? ResolveResultSelector(
        Func<object, object?, string?>? selector,
        MessageCompletionContext context)
    {
        if (selector is null || !HasUsableResult(context))
        {
            return null;
        }

        var selected = selector(context.Message, context.MessageResult);
        return string.IsNullOrWhiteSpace(selected) ? null : selected;
    }

    /// <summary>
    ///     Merges the properties projected from the result with the properties the handler pushed through the
    ///     scope.
    /// </summary>
    /// <param name="declaration">The declaration carrying the result properties selector.</param>
    /// <param name="context">How the mediation ended, carrying the message and the result the selector reads.</param>
    /// <param name="scope">The scope state the handler pushed, when it pushed any.</param>
    /// <returns>The merged properties, keyed with ordinal comparison.</returns>
    /// <remarks>
    ///     Entries whose key is <see langword="null" /> or blank are ignored. Where both sources supply the same
    ///     key, the scope value stands, because the handler knows what it did and the result only knows what it
    ///     returned. A selector that throws is not caught here, for the same reason
    ///     <see cref="ResolveResultSelector" /> does not catch.
    /// </remarks>
    private static Dictionary<string, string> ResolveProperties(
        AuditedDeclaration declaration,
        MessageCompletionContext context,
        AuditScopeState? scope)
    {
        var properties = new Dictionary<string, string>(StringComparer.Ordinal);

        if (declaration.ResultPropertiesSelector is not null && HasUsableResult(context))
        {
            var selected = declaration.ResultPropertiesSelector(context.Message, context.MessageResult);

            if (selected is not null)
            {
                foreach (var pair in selected)
                {
                    if (pair.Value is not null && !string.IsNullOrWhiteSpace(pair.Key))
                    {
                        properties[pair.Key] = pair.Value;
                    }
                }
            }
        }

        if (scope is not null)
        {
            foreach (var pair in scope.Properties)
            {
                if (pair.Value is not null && !string.IsNullOrWhiteSpace(pair.Key))
                {
                    properties[pair.Key] = pair.Value;
                }
            }
        }

        return properties;
    }

    /// <summary>
    ///     Gets whether the mediation ended in a way that produced a result the result selectors may read.
    /// </summary>
    /// <param name="context">How the mediation ended.</param>
    /// <returns>
    ///     <see langword="true" /> when the outcome is <see cref="MediationOutcome.Succeeded" /> or
    ///     <see cref="MediationOutcome.Answered" /> and a result is present.
    /// </returns>
    private static bool HasUsableResult(MessageCompletionContext context)
    {
        return context.Outcome is MediationOutcome.Succeeded or MediationOutcome.Answered
            && context.MessageResult is not null;
    }

    /// <summary>
    ///     Treats a missing or blank value as no value.
    /// </summary>
    /// <param name="value">The value to test.</param>
    /// <returns>The value, or <see langword="null" /> when it is <see langword="null" /> or blank.</returns>
    private static string? NonBlankOrNull(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? null : value;
    }

    /// <summary>
    ///     Reads a trace value carried on the ambient execution context, when present.
    /// </summary>
    /// <param name="key">The execution-context item key to read.</param>
    /// <returns>The value, or <see langword="null" /> when absent.</returns>
    private static string? ReadTraceItem(string key)
    {
        var executionContext = AmbientExecutionContext.GetCurrentOrDefault();

        if (executionContext is null)
        {
            return null;
        }

        return executionContext.Items.TryGetValue(key, out var value) ? value as string : null;
    }

    /// <summary>
    ///     Finds the command batch buffer for the current mediation, when the mediation runs inside a batch.
    /// </summary>
    /// <returns>The buffer, or <see langword="null" /> when no batch placed one in the execution-context items.</returns>
    private static AuditRecordBuffer? FindBatchBuffer()
    {
        var executionContext = AmbientExecutionContext.GetCurrentOrDefault();

        if (executionContext is null)
        {
            return null;
        }

        return executionContext.Items.TryGetValue(AuditRecordBuffer.ItemKey, out var stored)
            ? stored as AuditRecordBuffer
            : null;
    }

    /// <summary>
    ///     Resolves the audit declaration recorded for a message type.
    /// </summary>
    /// <param name="messageType">The concrete runtime message type.</param>
    /// <returns>The declaration, or <see langword="null" /> when the message declares no audit position.</returns>
    /// <remarks>
    ///     Attributes and definitions both contribute an <see cref="AuditDeclaration" /> during registration, so this is
    ///     one lookup by one key rather than a search through the sources. The declaration is read through the
    ///     descriptor the mediation resolved: an unregistered runtime type mediated through a base descriptor is
    ///     audited under that descriptor's declaration, exactly as if the type had been registered, so whether a
    ///     mediation leaves a record never depends on scan coverage.
    /// </remarks>
    private AuditDeclaration? ResolveDeclaration(Type messageType)
    {
        var descriptor = new ActualTypeOrFirstAssignableTypeMessageResolveStrategy().Find(messageType, _registry);

        if (descriptor is null)
        {
            return null;
        }

        return descriptor.Metadata.TryGet<AuditDeclaration>(out var declaration) ? declaration : null;
    }
}
