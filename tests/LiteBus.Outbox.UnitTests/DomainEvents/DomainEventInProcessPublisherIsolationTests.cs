using LiteBus.Events.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.DomainEvents;

namespace LiteBus.Outbox.UnitTests.DomainEvents;

/// <summary>
///     Verifies in-process publication isolates one failing event so the remaining events still publish.
/// </summary>
public sealed class DomainEventInProcessPublisherIsolationTests
{
    /// <summary>
    ///     Verifies a failing plain event and a failing interface event do not stop later publication.
    /// </summary>
    [Fact]
    public async Task PublishAsync_should_publish_remaining_events_after_a_failure()
    {
        var mediator = new RecordingEventMediator();
        var staged = new[]
        {
            Staged(new FailingPlainEvent()),
            Staged(new FailingInterfaceEvent()),
            Staged(new SurvivingPlainEvent())
        };

        await DomainEventInProcessPublisher.PublishAsync(mediator, staged, CancellationToken.None).ConfigureAwait(false);

        mediator.PublishedTypes.Should().Equal(typeof(SurvivingPlainEvent));
    }

    /// <summary>
    ///     Verifies caller cancellation still stops publication instead of being logged as a per-event failure.
    /// </summary>
    [Fact]
    public async Task PublishAsync_when_cancelled_should_stop_publication()
    {
        var mediator = new RecordingEventMediator();
        var staged = new[] { Staged(new SurvivingPlainEvent()) };

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var act = () => DomainEventInProcessPublisher.PublishAsync(mediator, staged, cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>().ConfigureAwait(false);
        mediator.PublishedTypes.Should().BeEmpty();
    }

    /// <summary>
    ///     Creates one staged in-process event carrying a recorded cause.
    /// </summary>
    /// <param name="domainEvent">The recorded domain event.</param>
    /// <returns>The staged entry.</returns>
    private static StagedInProcessDomainEvent Staged(object domainEvent)
    {
        return new StagedInProcessDomainEvent(
            domainEvent,
            new MediationCause("correlation-1", "causation-1", MediationCauseSource.DomainEvent),
            null,
            null);
    }

    /// <summary>
    ///     A plain domain event whose publication always fails.
    /// </summary>
    private sealed record FailingPlainEvent;

    /// <summary>
    ///     An interface domain event whose publication always fails.
    /// </summary>
    private sealed record FailingInterfaceEvent : IEvent;

    /// <summary>
    ///     A plain domain event whose publication succeeds.
    /// </summary>
    private sealed record SurvivingPlainEvent;

    /// <summary>
    ///     An event mediator double failing the probe failure events and recording successful publications.
    /// </summary>
    private sealed class RecordingEventMediator : IEventMediator
    {
        /// <summary>
        ///     Gets the runtime types of the events published successfully, in publication order.
        /// </summary>
        public List<Type> PublishedTypes { get; } = [];

        /// <inheritdoc />
        public Task PublishAsync(IEvent @event, EventMediationSettings? eventMediationSettings = null, CancellationToken cancellationToken = default)
        {
            if (@event is FailingInterfaceEvent)
            {
                throw new InvalidOperationException("Interface event publication failed.");
            }

            PublishedTypes.Add(@event.GetType());

            return Task.CompletedTask;
        }

        /// <inheritdoc />
        public Task PublishAsync<TEvent>(TEvent @event, EventMediationSettings? eventMediationSettings = null, CancellationToken cancellationToken = default)
            where TEvent : notnull
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (@event is FailingPlainEvent)
            {
                throw new InvalidOperationException("Plain event publication failed.");
            }

            PublishedTypes.Add(@event.GetType());

            return Task.CompletedTask;
        }
    }
}
