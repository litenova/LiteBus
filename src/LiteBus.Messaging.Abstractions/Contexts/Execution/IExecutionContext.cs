using System;
using System.Collections.Generic;
using System.Threading;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Carries the state of one mediation: cancellation, start instant, identity, lineage, shared data, tags,
///     and result.
/// </summary>
/// <remarks>
///     The mediator creates the context at the start of a mediation and it stays available through pre-handlers,
///     the main handler, post-handlers, and error handlers.
/// </remarks>
public interface IExecutionContext
{
    /// <summary>
    ///     Gets the cancellation token handlers observe for this mediation.
    /// </summary>
    /// <value>The token handlers observe to stop work when the caller abandons the mediation.</value>
    /// <remarks>
    ///     Handlers observe this token and stop work when it fires. It does not deny a message; a denial is a
    ///     pipeline decision from a guard and reports <see cref="MediationOutcome.Denied" />.
    /// </remarks>
    CancellationToken CancellationToken { get; }

    /// <summary>
    ///     Gets the instant this mediation started, read once from the configured <see cref="TimeProvider" /> at creation.
    /// </summary>
    /// <value>The single clock reading every stage of this mediation observes.</value>
    /// <remarks>
    ///     Every stage of one mediation observes the same instant, so a timestamp written by a guard and a duration
    ///     measured by a post-handler share one clock reading. A nested mediation creates its own context and reads its
    ///     own instant.
    /// </remarks>
    DateTimeOffset HandledAt { get; }

    /// <summary>
    ///     Gets who this mediation runs for: the calling principal and the tenant the work belongs to.
    /// </summary>
    /// <value><see cref="ExecutionIdentity.Anonymous" /> by default; the mediator resolves a real identity once per mediation.</value>
    /// <remarks>
    ///     See <see cref="ExecutionIdentity" /> for the resolution order.
    /// </remarks>
    ExecutionIdentity Identity => ExecutionIdentity.Anonymous;

    /// <summary>
    ///     Gets the runtime type of the message this mediation handles.
    /// </summary>
    /// <value>
    ///     The message type, or <see langword="null" /> when the context does not track it.
    /// </value>
    Type? MessageType => null;

    /// <summary>
    ///     Gets the execution context of the mediation that started this one.
    /// </summary>
    /// <value>
    ///     The enclosing mediation's context, or <see langword="null" /> for a root mediation such as an HTTP request,
    ///     a durable dispatcher, an inbox processor or a recurring command loop.
    /// </value>
    /// <remarks>
    ///     A handler that sends or publishes another message starts a nested mediation whose parent is the handler's
    ///     own context. Walking <see cref="Parent" /> gives the chain of messages that led to the current one, which
    ///     nesting rules and authorization policies read.
    /// </remarks>
    IExecutionContext? Parent => null;

    /// <summary>
    ///     Gets the committed fact that caused this root mediation.
    /// </summary>
    /// <value>
    ///     The cause carried as data, or <see langword="null" /> for a nested mediation or an application-started root.
    /// </value>
    /// <remarks>
    ///     A root started by a boundary carries its cause as data rather than inheriting ambient context. Entry points
    ///     that set <see cref="Cause" /> leave <see cref="Parent" /> as <see langword="null" />, so processor delivery
    ///     and immediate delivery observe identical lineage.
    /// </remarks>
    MediationCause? Cause => null;

    /// <summary>
    ///     Gets the string-keyed values shared through this mediation pipeline.
    /// </summary>
    /// <value>The string-keyed collection stages use to pass flags and interop data without changing the message contract.</value>
    /// <remarks>
    ///     Stages share state through this collection without changing the message contract; for example, a
    ///     pre-handler can set a flag a validator reads. Event handlers running in parallel over one mediation
    ///     may read and write concurrently; two handlers racing to set the same key leave whichever landed last.
    /// </remarks>
    public IDictionary<string, object> Items { get; }

    /// <summary>
    ///     Gets the type-keyed store one pipeline stage uses to hand a resolved value to a later one.
    /// </summary>
    /// <value>The store for values keyed by type, preferred over <see cref="Items" /> for objects.</value>
    /// <remarks>
    ///     Prefer this over <see cref="Items" /> whenever the thing being passed is an object rather than a flag. A
    ///     guard that loads an aggregate to decide whether the caller may act stores it here, and the main handler takes
    ///     it instead of loading it again. <see cref="Items" /> remains for string-keyed interop, where the key comes
    ///     from outside the process and there is no type to key on.
    /// </remarks>
    IHandleContextData Data { get; }

    /// <summary>
    ///     Gets the tags that filter which pre, main, and post handlers run in this mediation.
    /// </summary>
    /// <value>The routing tags for this mediation; only handlers with matching tags run.</value>
    IReadOnlyCollection<string> Tags { get; }

    /// <summary>
    ///     Holds the result produced by the main handler for this mediation.
    /// </summary>
    /// <value>
    ///     The value the main handler produced, or a post-handler replacement. <see langword="null" /> until a handler
    ///     sets it.
    /// </value>
    /// <remarks>
    ///     The main handler sets the value the caller receives. A post-handler may overwrite it. A shortcut
    ///     supplies its result through the answer it returns rather than through this property.
    /// </remarks>
    object? MessageResult { get; set; }

    /// <summary>
    ///     Gets a value indicating whether post-handlers are suppressed for this mediation.
    /// </summary>
    /// <value><see langword="true" /> after <see cref="SuppressPostHandlers" /> runs; otherwise <see langword="false" />.</value>
    bool PostHandlersSuppressed { get; }

    /// <summary>
    ///     Suppresses the post-handlers that have not run yet.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         Use this when the work turned out to be a no-op and the reactions to it should not fire. An idempotent
    ///         command that detects it already ran can return the existing result while suppressing the post-handler
    ///         that publishes its domain events.
    ///     </para>
    ///     <para>
    ///         Unlike a guard or a shortcut, this does not stop the calling handler and does not change the outcome. The
    ///         mediation still reports <see cref="MediationOutcome.Succeeded" />, because the main handler ran. To skip
    ///         the work itself, implement <see cref="IMessageShortcut{TMessage}" />; to deny the message, implement
    ///         <see cref="IMessageGuard{TMessage}" />.
    ///     </para>
    /// </remarks>
    void SuppressPostHandlers();
}
