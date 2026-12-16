using LiteBus.Messaging;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Saga.Abstractions;
using LiteBus.Testing;
using PaymentTakenEvent = LiteBus.Outbox.UnitTests.Testing.OutboxTestingHarness.PaymentTakenEvent;

namespace LiteBus.Outbox.UnitTests.Testing;

/// <summary>
///     Verifies due saga wakeup delivery and single-saga resume through <see cref="SagaTestHelpers" />.
/// </summary>
[Collection("Sequential")]
public sealed class SagaTestHelpersTests : LiteBusTestBase
{
    /// <summary>
    ///     Verifies only due wakeup envelopes are delivered while future wakeups and unrelated envelopes stay pending.
    /// </summary>
    [Fact]
    public async Task RunDueSagaWakeupsAsync_should_deliver_only_due_wakeups()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var provider = harness.BuildHarnessProvider();

        var dueReceipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<SagaOrchestratorWakeup>.From(new SagaOrchestratorWakeup("test-erasure", "ws-due"))).ConfigureAwait(false);
        var futureReceipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<SagaOrchestratorWakeup>.ScheduledAt(
                new SagaOrchestratorWakeup("test-erasure", "ws-future"),
                harness.Clock.GetUtcNow().AddHours(1))).ConfigureAwait(false);
        var paymentReceipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<PaymentTakenEvent>.From(new PaymentTakenEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);

        var result = await SagaTestHelpers.RunDueSagaWakeupsAsync(provider).ConfigureAwait(false);

        result.LeasedCount.Should().Be(1);
        result.SucceededCount.Should().Be(1);
        result.FailedCount.Should().Be(0);
        harness.Store.Get(dueReceipt.Id).Status.Should().Be(OutboxStatus.Published);
        harness.Store.Get(futureReceipt.Id).Status.Should().Be(OutboxStatus.Pending);
        harness.Store.Get(paymentReceipt.Id).Status.Should().Be(OutboxStatus.Pending);
        harness.Dispatcher.DispatchedEnvelopes.Should().ContainSingle();
        harness.Dispatcher.DispatchedEnvelopes[0].ContractName.Should().Be(SagaOrchestratorWakeup.ContractName);
    }

    /// <summary>
    ///     Verifies a host without due wakeups returns an empty pass and leaves other envelopes untouched.
    /// </summary>
    [Fact]
    public async Task RunDueSagaWakeupsAsync_when_nothing_is_due_should_return_an_empty_pass()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var provider = harness.BuildHarnessProvider();

        var paymentReceipt = await harness.Writer.EnqueueAsync(
            OutboxEnqueueItem<PaymentTakenEvent>.From(new PaymentTakenEvent { OrderId = Guid.NewGuid() })).ConfigureAwait(false);

        var result = await SagaTestHelpers.RunDueSagaWakeupsAsync(provider).ConfigureAwait(false);

        result.LeasedCount.Should().Be(0);
        result.SucceededCount.Should().Be(0);
        harness.Store.Get(paymentReceipt.Id).Status.Should().Be(OutboxStatus.Pending);
        harness.Dispatcher.DispatchedEnvelopes.Should().BeEmpty();
    }

    /// <summary>
    ///     Verifies resume enqueues one wakeup for the saga correlation with its tenant and delivers it.
    /// </summary>
    [Fact]
    public async Task ResumeSagaAsync_should_deliver_one_tenanted_wakeup_for_the_correlation()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var provider = harness.BuildHarnessProvider();

        await SagaTestHelpers.ResumeSagaAsync(provider, "test-erasure", "ws-resume", tenantId: "tenant-a").ConfigureAwait(false);

        var sut = new OutboxTestHarness(provider);
        var wakeups = await sut.ReadEnvelopesAsync(
            new OutboxMessageFilter { ContractName = SagaOrchestratorWakeup.ContractName }).ConfigureAwait(false);

        wakeups.Should().ContainSingle();
        wakeups[0].Status.Should().Be(OutboxStatus.Published);
        wakeups[0].TenantId.Should().Be("tenant-a");

        var serializer = new SystemTextJsonMessageSerializer();
        var delivered = await serializer
            .DeserializeAsync(typeof(SagaOrchestratorWakeup), wakeups[0].Payload)
            .ConfigureAwait(false) as SagaOrchestratorWakeup;

        delivered.Should().NotBeNull();
        delivered!.SagaDefinitionId.Should().Be("test-erasure");
        delivered.CorrelationKey.Should().Be("ws-resume");
        harness.Dispatcher.DispatchedEnvelopes.Should().ContainSingle();
    }

    /// <summary>
    ///     Verifies blank saga identifiers and a null provider are rejected before any wakeup is staged.
    /// </summary>
    [Fact]
    public async Task ResumeSagaAsync_when_arguments_are_blank_should_throw_without_staging()
    {
        var harness = new OutboxTestingHarness(new RetryOptions { UseJitter = false });
        var provider = harness.BuildHarnessProvider();

        Func<Task> blankDefinition = () => SagaTestHelpers.ResumeSagaAsync(provider, " ", "ws-1");
        Func<Task> blankCorrelation = () => SagaTestHelpers.ResumeSagaAsync(provider, "test-erasure", " ");
        Func<Task> nullProvider = () => SagaTestHelpers.ResumeSagaAsync(null!, "test-erasure", "ws-1");
        Func<Task> nullRunProvider = () => SagaTestHelpers.RunDueSagaWakeupsAsync(null!);

        await blankDefinition.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
        await blankCorrelation.Should().ThrowAsync<ArgumentException>().ConfigureAwait(false);
        await nullProvider.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
        await nullRunProvider.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);

        var sut = new OutboxTestHarness(provider);
        var wakeups = await sut.ReadEnvelopesAsync(
            new OutboxMessageFilter { ContractName = SagaOrchestratorWakeup.ContractName }).ConfigureAwait(false);
        wakeups.Should().BeEmpty();
    }
}
