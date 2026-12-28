using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.Contexts.Execution;

/// <inheritdoc cref="IExecutionContext" />
internal sealed class ExecutionContext : IExecutionContext
{
    public ExecutionContext(
        IEnumerable<string> tags,
        IDictionary<string, object> items,
        TimeProvider timeProvider,
        ExecutionIdentity identity,
        CancellationToken cancellationToken,
        Type? messageType = null,
        IExecutionContext? parent = null,
        MediationCause? cause = null)
        : this(tags, items, timeProvider, new Lazy<ExecutionIdentity>(ValidIdentity(identity)), cancellationToken, messageType, parent, cause)
    {
    }

    public ExecutionContext(
        IEnumerable<string> tags,
        IDictionary<string, object> items,
        TimeProvider timeProvider,
        Lazy<ExecutionIdentity> identity,
        CancellationToken cancellationToken,
        Type? messageType = null,
        IExecutionContext? parent = null,
        MediationCause? cause = null)
    {
        ArgumentNullException.ThrowIfNull(timeProvider);
        ArgumentNullException.ThrowIfNull(identity);

        CancellationToken = cancellationToken;
        Tags = tags.ToList();
        Items = new ConcurrentDictionary<string, object>(items);
        Data = new HandleContextData();
        HandledAt = timeProvider.GetUtcNow();
        _identity = identity;
        MessageType = messageType;
        Parent = parent;
        Cause = cause;
    }

    private readonly Lazy<ExecutionIdentity> _identity;

    /// <inheritdoc />
    public CancellationToken CancellationToken { get; }

    /// <inheritdoc />
    public DateTimeOffset HandledAt { get; }

    /// <inheritdoc />
    public ExecutionIdentity Identity => _identity.Value;

    /// <inheritdoc />
    public Type? MessageType { get; }

    /// <inheritdoc />
    public IExecutionContext? Parent { get; }

    /// <inheritdoc />
    public MediationCause? Cause { get; }

    /// <inheritdoc />
    public IDictionary<string, object> Items { get; }

    /// <inheritdoc />
    public IHandleContextData Data { get; }

    /// <inheritdoc />
    public IReadOnlyCollection<string> Tags { get; }

    /// <inheritdoc />
    public object? MessageResult { get; set; }

    /// <inheritdoc />
    public bool PostHandlersSuppressed { get; private set; }

    /// <inheritdoc />
    public void SuppressPostHandlers()
    {
        PostHandlersSuppressed = true;
    }

    private static ExecutionIdentity ValidIdentity(ExecutionIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        return identity;
    }
}
