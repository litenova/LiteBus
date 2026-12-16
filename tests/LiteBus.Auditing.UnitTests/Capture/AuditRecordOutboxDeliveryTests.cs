using LiteBus.Auditing.Capture;
using LiteBus.Auditing.Abstractions;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Auditing.UnitTests.Capture;

/// <summary>
///     Verifies that audit records travel through the transactional outbox to the audit store, idempotent by record
///     id.
/// </summary>
public sealed class AuditRecordOutboxDeliveryTests
{
    [Fact]
    public async Task An_enqueued_record_is_written_to_the_store_on_delivery()
    {
        var trail = new RecordingAuditTrail();
        var outbox = new RecordingAuditOutbox();
        var coordinator = new AuditCaptureCoordinator(trail, outbox);
        var record = TestAuditRecords.WithOutcome(AuditOutcome.Succeeded);

        await coordinator.CaptureAsync(record, AuditCapture.AfterCommitThroughOutbox(), CancellationToken.None)
            .ConfigureAwait(false);

        var delivered = outbox.AuditItems.Should().ContainSingle().Subject.Message;
        var handler = new AuditRecordOutboxHandler(coordinator);

        await handler.HandleAsync(delivered, CancellationToken.None).ConfigureAwait(false);

        var stored = trail.Records.Should().ContainSingle().Subject;
        stored.Should().Be(record);
        stored.Id.Should().Be(record.Id);

        // Delivery must not capture the record again: capturing a delivered success through the outbox would
        // enqueue it again without end.
        outbox.AuditItems.Should().ContainSingle();
    }

    [Fact]
    public async Task A_redelivered_record_keeps_its_id()
    {
        var writer = new RecordingDeliveredRecordWriter();
        var handler = new AuditRecordOutboxHandler(writer);
        var message = new AuditRecordOutboxMessage(TestAuditRecords.WithOutcome(AuditOutcome.Succeeded));

        await handler.HandleAsync(message, CancellationToken.None).ConfigureAwait(false);
        await handler.HandleAsync(message, CancellationToken.None).ConfigureAwait(false);

        writer.Records.Should().HaveCount(2);
        writer.Records[0].Id.Should().Be(message.Record.Id);
        writer.Records[1].Id.Should().Be(message.Record.Id);
    }

    [Fact]
    public async Task A_record_written_through_the_coordinator_is_not_reenqueued()
    {
        var trail = new RecordingAuditTrail();
        var outbox = new RecordingAuditOutbox();
        var coordinator = new AuditCaptureCoordinator(trail, outbox);
        var record = TestAuditRecords.WithOutcome(AuditOutcome.Succeeded);

        await coordinator.WriteDeliveredAsync(record, CancellationToken.None).ConfigureAwait(false);

        trail.Records.Should().ContainSingle().Subject.Should().Be(record);
        outbox.AuditItems.Should().BeEmpty();
    }

    [Fact]
    public void The_carrier_contract_is_stable()
    {
        var contract = typeof(AuditRecordOutboxMessage)
            .GetCustomAttributes(typeof(MessageContractAttribute), inherit: false)
            .Should().ContainSingle().Subject as MessageContractAttribute;

        contract.Should().NotBeNull();
        contract!.Name.Should().Be("litebus.audit-record");
        contract.Version.Should().Be(1);
    }

    [Fact]
    public void The_carrier_is_exempt_from_auditing()
    {
        typeof(AuditRecordOutboxMessage)
            .GetCustomAttributes(typeof(AuditExemptAttribute), inherit: false)
            .Should().ContainSingle();
    }

    [Fact]
    public async Task Delivering_without_a_message_throws()
    {
        var handler = new AuditRecordOutboxHandler(new RecordingDeliveredRecordWriter());

        var act = async () => await handler.HandleAsync(null!, CancellationToken.None).ConfigureAwait(false);

        await act.Should().ThrowAsync<ArgumentNullException>().ConfigureAwait(false);
    }

    [Fact]
    public void Creating_the_handler_without_a_writer_throws()
    {
        var act = () => new AuditRecordOutboxHandler(null!);

        act.Should().Throw<ArgumentNullException>();
    }
}
