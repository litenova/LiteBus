using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Events.Abstractions;

namespace LiteBus.Testing;

/// <summary>
///     Records events published through <see cref="IEventMediator" /> for test assertions.
/// </summary>
/// <remarks>
///     All members are thread-safe. <see cref="Events" /> returns a snapshot, so a held reference never observes later
///     publications and mutating it never affects the recorded history.
/// </remarks>
/// <example>
///     Record a published event and assert it was recorded:
///     <code>
///         var mediator = new TestEventMediator();
///         await mediator.PublishAsync(new OrderPlacedEvent());
///         mediator.Events.Should().ContainSingle(@event => @event is OrderPlacedEvent);
///     </code>
/// </example>
public sealed class TestEventMediator : IEventMediator
{
    private readonly List<object> _events = [];

    private readonly object _sync = new();

    /// <summary>
    ///     Gets a snapshot of the events recorded since construction or the last <see cref="Clear" /> call.
    /// </summary>
    /// <value>One entry per published event, in publish order.</value>
    public IReadOnlyList<object> Events
    {
        get
        {
            lock (_sync)
            {
                return [.. _events];
            }
        }
    }

    /// <inheritdoc />
    public Task PublishAsync(
        IEvent @event,
        EventMediationSettings? eventMediationSettings = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(@event);

        lock (_sync)
        {
            _events.Add(@event);
        }

        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task PublishAsync<TEvent>(
        TEvent @event,
        EventMediationSettings? eventMediationSettings = null,
        CancellationToken cancellationToken = default)
        where TEvent : notnull
    {
        ArgumentNullException.ThrowIfNull(@event);

        lock (_sync)
        {
            _events.Add(@event);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    ///     Clears recorded events.
    /// </summary>
    public void Clear()
    {
        lock (_sync)
        {
            _events.Clear();
        }
    }
}
