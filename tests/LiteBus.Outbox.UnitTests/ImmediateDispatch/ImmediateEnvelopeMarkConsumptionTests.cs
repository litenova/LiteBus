using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Outbox.ImmediateDispatch;
using LiteBus.Outbox.Storage.InMemory;
using LiteBus.Testing;

namespace LiteBus.Outbox.UnitTests.ImmediateDispatch;

/// <summary>
///     Verifies immediate envelope marks are consumed once, so the factory mark set stays bounded.
/// </summary>
public sealed class ImmediateEnvelopeMarkConsumptionTests
{
    /// <summary>
    ///     The contract name of the immediate probe event.
    /// </summary>
    private const string ImmediateContractName = "tests.immediate.mark-consumption";

    /// <summary>
    ///     The contract name of the plain probe event.
    /// </summary>
    private const string PlainContractName = "tests.plain.mark-consumption";

    /// <summary>
    ///     Verifies recording a staged immediate envelope consumes its mark.
    /// </summary>
    [Fact]
    public async Task RecordStagedImmediateEnvelope_should_consume_the_mark()
    {
        var tracker = new StagedImmediateEnvelopes();
        var factory = CreateFactory(clock: new ManualTimeProvider(DateTimeOffset.UtcNow), tracker);
        var messageId = Guid.NewGuid();

        var metadata = OutboxEnqueueMetadata.Immediate with { Identity = new MessageIdentity.Supplied(messageId) };
        var item = OutboxEnqueueItem<ImmediateProbeEvent>.From(new ImmediateProbeEvent(), metadata);

        var envelope = await factory.CreateAsync(item).ConfigureAwait(false);
        envelope.Id.Should().Be(messageId);

        factory.RecordStagedImmediateEnvelope(messageId);
        tracker.Drain().Should().Equal(messageId);

        factory.RecordStagedImmediateEnvelope(messageId);
        tracker.Drain().Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies the plain outbox writer discards the mark for envelopes it appends directly.
    /// </summary>
    [Fact]
    public async Task Plain_writer_append_should_discard_the_mark()
    {
        var tracker = new StagedImmediateEnvelopes();
        var factory = CreateFactory(clock: new ManualTimeProvider(DateTimeOffset.UtcNow), tracker);
        var outbox = new Outbox(new InMemoryOutboxStore(), factory);
        var messageId = Guid.NewGuid();

        var metadata = OutboxEnqueueMetadata.Immediate with { Identity = new MessageIdentity.Supplied(messageId) };
        var item = OutboxEnqueueItem<ImmediateProbeEvent>.From(new ImmediateProbeEvent(), metadata);

        var receipt = await outbox.EnqueueAsync(item).ConfigureAwait(false);
        receipt.Id.Should().Be(messageId);

        factory.RecordStagedImmediateEnvelope(messageId);
        tracker.Drain().Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies recording an unmarked envelope identifier is ignored.
    /// </summary>
    [Fact]
    public async Task RecordStagedImmediateEnvelope_for_unmarked_envelope_should_be_ignored()
    {
        var tracker = new StagedImmediateEnvelopes();
        var factory = CreateFactory(clock: new ManualTimeProvider(DateTimeOffset.UtcNow), tracker);

        var envelope = await factory.CreateAsync(OutboxEnqueueItem<PlainProbeEvent>.From(new PlainProbeEvent())).ConfigureAwait(false);

        factory.RecordStagedImmediateEnvelope(envelope.Id);
        tracker.Drain().Should().BeEmpty();
    }

    /// <summary>
    ///     Creates a factory marking immediate envelopes and reporting staged ones into the given tracker.
    /// </summary>
    /// <param name="clock">The clock supplied to the factory.</param>
    /// <param name="tracker">The tracker receiving recorded staged identifiers.</param>
    /// <returns>The configured factory.</returns>
    private static OutboxEnvelopeFactory CreateFactory(TimeProvider clock, StagedImmediateEnvelopes tracker)
    {
        var contracts = new MessageContractRegistry();
        contracts.Register<ImmediateProbeEvent>(ImmediateContractName);
        contracts.Register<PlainProbeEvent>(PlainContractName);

        return new OutboxEnvelopeFactory(
            contracts,
            new SystemTextJsonMessageSerializer(),
            clock,
            null,
            null,
            null,
            new OutboxEnqueueOptions(),
            new OutboxImmediateDispatchOptions(),
            new TrackerServiceProvider(tracker),
            null);
    }

    /// <summary>
    ///     An event type marked for immediate dispatch.
    /// </summary>
    [DispatchImmediately]
    private sealed record ImmediateProbeEvent;

    /// <summary>
    ///     An event type without the immediate dispatch attribute.
    /// </summary>
    private sealed record PlainProbeEvent;

    /// <summary>
    ///     A service provider resolving only the staged immediate envelopes tracker.
    /// </summary>
    private sealed class TrackerServiceProvider : IServiceProvider
    {
        /// <summary>
        ///     Gets the tracker resolved by this provider.
        /// </summary>
        private readonly StagedImmediateEnvelopes _tracker;

        /// <summary>
        ///     Initializes a new instance of the <see cref="TrackerServiceProvider" /> class.
        /// </summary>
        /// <param name="tracker">The tracker to resolve.</param>
        public TrackerServiceProvider(StagedImmediateEnvelopes tracker)
        {
            _tracker = tracker;
        }

        /// <inheritdoc />
        public object? GetService(Type serviceType)
        {
            return serviceType == typeof(StagedImmediateEnvelopes) ? _tracker : null;
        }
    }
}
