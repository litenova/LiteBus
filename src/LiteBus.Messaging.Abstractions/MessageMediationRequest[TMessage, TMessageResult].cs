using System;
using System.Collections.Generic;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Carries the per-mediation inputs for <see cref="IMessageMediator.Mediate{TMessage, TMessageResult}" />:
///     resolve strategy, mediation strategy, tags, and context.
/// </summary>
/// <typeparam name="TMessage">The message type being mediated.</typeparam>
/// <typeparam name="TMessageResult">The result type the mediation produces.</typeparam>
/// <remarks>
///     Cancellation is passed separately on <see cref="IMessageMediator.Mediate{TMessage, TMessageResult}" />,
///     never on this request.
/// </remarks>
public sealed record MessageMediationRequest<TMessage, TMessageResult> where TMessage : notnull
{
    /// <summary>
    ///     Strategy that matches the message type to its descriptor. Required.
    /// </summary>
    /// <value>
    ///     Required. No default.
    /// </value>
    public required IMessageResolveStrategy MessageResolveStrategy { get; init; }

    /// <summary>
    ///     Strategy that runs the handler pipeline and produces the result. Required.
    /// </summary>
    /// <value>
    ///     Required. No default.
    /// </value>
    public required IMessageMediationStrategy<TMessage, TMessageResult> MessageMediationStrategy { get; init; }

    /// <summary>
    ///     Tags that filter which handlers participate in this mediation. Required.
    /// </summary>
    /// <value>
    ///     Required. No default.
    /// </value>
    /// <remarks>
    ///     Only handlers carrying a listed tag run.
    /// </remarks>
    public required IEnumerable<string> Tags { get; init; }

    /// <summary>
    ///     Whether a plain message with no handler contracts registers itself on first mediation.
    /// </summary>
    /// <value>
    ///     <see langword="false" /> by default. When <see langword="true" />, a message implementing no
    ///     message interface registers in the registry when first encountered.
    /// </value>
    public bool RegisterPlainMessagesOnSpot { get; init; }

    /// <summary>
    ///     Shared items carried through the pipeline for this mediation, keyed by name.
    /// </summary>
    /// <value>
    ///     Empty dictionary by default. Pipeline stages read and write entries without changing the
    ///     message contract.
    /// </value>
    public IDictionary<string, object> Items { get; init; } = new Dictionary<string, object>();

    /// <summary>
    ///     Identity this mediation runs for.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> by default. The mediator then resolves identity from an enclosing
    ///     mediation or the registered <see cref="IExecutionIdentityProvider" />.
    /// </value>
    public ExecutionIdentity? Identity { get; init; }

    /// <summary>
    ///     Committed fact that caused this mediation.
    /// </summary>
    /// <value>
    ///     <see langword="null" /> for an application-started or nested mediation. Dispatchers set it
    ///     from envelope fields for a root mediation, and the mediator copies it into the execution context.
    /// </value>
    public MediationCause? Cause { get; init; }

    /// <summary>
    ///     Predicate over each candidate handler descriptor, applied after tag filtering.
    /// </summary>
    /// <value>
    ///     Default accepts every descriptor. Return <see langword="false" /> to exclude a handler
    ///     from this mediation.
    /// </value>
    public Func<IHandlerDescriptor, bool> HandlerPredicate { get; init; } = _ => true;

    /// <summary>
    ///     Caller-owned dispatch scope this mediation resolves handlers and services from.
    /// </summary>
    /// <value>
    ///     The caller's dispatch scope, or <see langword="null" /> (the default) to create and dispose one scope for
    ///     this mediation.
    /// </value>
    /// <remarks>
    ///     A command batch sets it so every command in the batch shares one unit of work, one transactional outbox
    ///     and one set of scoped services. The mediator never disposes a scope supplied here; its owner does.
    /// </remarks>
    public IMessageDispatchScope? DispatchScope { get; init; }
}
