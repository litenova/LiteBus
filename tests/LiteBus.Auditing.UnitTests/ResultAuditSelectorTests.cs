using System.Collections;
using System.Diagnostics.CodeAnalysis;
using LiteBus.Auditing;
using LiteBus.Auditing.Abstractions;
using LiteBus.Auditing.Recording;
using LiteBus.Auditing.UnitTests.Capture;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Auditing.UnitTests;

/// <summary>
///     Verifies that target, reason, and property selectors declared against the mediation result reach the audit
///     record on a successful mediation, and that the writer keeps its established precedence on every other ending.
/// </summary>
public sealed class ResultAuditSelectorTests
{
    /// <summary>
    ///     The result selectors supply the target, the reason, and the properties on a successful mediation.
    /// </summary>
    [Fact]
    public async Task Result_selectors_supply_the_target_reason_and_properties_on_success()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order", targetKind: "order")
            .WithTargetFrom<ResultOrderCommand>(command => command.OrderId)
            .WithTargetFromResult<ResultOrderCommand, CreatedOrder>((_, result) => result.Id)
            .WithReasonFromResult<CreatedOrder>(result => $"created as {result.Note}")
            .WithPropertiesFromResult<ResultOrderCommand, CreatedOrder>((_, result) =>
            [
                new KeyValuePair<string, string>("source", "result"),
                new KeyValuePair<string, string>("orderId", result.Id)
            ]);

        var record = await WriteSingleAsync(
                declaration,
                Completion(MediationOutcome.Succeeded, new CreatedOrder("order-42", "minted")))
            .ConfigureAwait(false);

        record.TargetId.Should().Be("order-42");
        record.Reason.Should().Be("created as minted");
        record.Properties["source"].Should().Be("result");
        record.Properties["orderId"].Should().Be("order-42");
    }

    /// <summary>
    ///     The result selectors also supply values when a shortcut answered the mediation with a result.
    /// </summary>
    [Fact]
    public async Task Result_selectors_supply_values_on_an_answered_mediation()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithTargetFromResult<CreatedOrder>(result => result.Id)
            .WithReasonFromResult<CreatedOrder>(result => $"answered {result.Note}");

        var record = await WriteSingleAsync(
                declaration,
                Completion(MediationOutcome.Answered, new CreatedOrder("order-9", "again")))
            .ConfigureAwait(false);

        record.TargetId.Should().Be("order-9");
        record.Reason.Should().Be("answered again");
        record.Outcome.Should().Be(AuditOutcome.Succeeded);
    }

    /// <summary>
    ///     On a denied mediation the result selectors never run, and the message selector still supplies the target.
    /// </summary>
    [Fact]
    public async Task Message_selectors_supply_the_target_when_denied_and_result_selectors_do_not_run()
    {
        var resultInvoked = false;
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithTargetFrom<ResultOrderCommand>(command => command.OrderId)
            .WithTargetFromResult<ResultOrderCommand, CreatedOrder>((_, result) =>
            {
                resultInvoked = true;
                return result.Id;
            })
            .WithPropertiesFromResult<CreatedOrder>(result =>
            {
                resultInvoked = true;
                return [new KeyValuePair<string, string>("source", "result")];
            });

        var record = await WriteSingleAsync(
                declaration,
                Completion(
                    MediationOutcome.Denied,
                    new CreatedOrder("order-42", "minted"),
                    reason: "denied by pipeline"))
            .ConfigureAwait(false);

        record.TargetId.Should().Be("order-from-message");
        record.Reason.Should().Be("denied by pipeline");
        record.Properties.Count.Should().Be(0);
        resultInvoked.Should().BeFalse();
    }

    /// <summary>
    ///     On a failed mediation the result selectors never run, and the message selectors supply target and reason.
    /// </summary>
    [Fact]
    public async Task Message_selectors_supply_target_and_reason_when_failed_and_result_selectors_do_not_run()
    {
        var resultInvoked = false;
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithTargetFrom<ResultOrderCommand>(command => command.OrderId)
            .WithReasonFrom<ResultOrderCommand>(command => command.Justification)
            .WithTargetFromResult<CreatedOrder>(result =>
            {
                resultInvoked = true;
                return result.Id;
            })
            .WithReasonFromResult<CreatedOrder>(result =>
            {
                resultInvoked = true;
                return result.Note;
            })
            .WithPropertiesFromResult<CreatedOrder>(result =>
            {
                resultInvoked = true;
                return [new KeyValuePair<string, string>("source", "result")];
            });

        var record = await WriteSingleAsync(
                declaration,
                Completion(
                    MediationOutcome.Failed,
                    new CreatedOrder("order-42", "minted"),
                    exception: new InvalidOperationException("the handler failed")))
            .ConfigureAwait(false);

        record.TargetId.Should().Be("order-from-message");
        record.Reason.Should().Be("justification from message");
        record.Properties.Count.Should().Be(0);
        record.Outcome.Should().Be(AuditOutcome.Failed);
        resultInvoked.Should().BeFalse();
    }

    /// <summary>
    ///     Values pushed through the scope win over the result selectors, and result properties still merge in.
    /// </summary>
    [Fact]
    public async Task The_scope_wins_over_result_selectors_and_result_properties_still_merge()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithTargetFromResult<CreatedOrder>(result => result.Id)
            .WithReasonFromResult<CreatedOrder>(result => result.Note)
            .WithPropertiesFromResult<CreatedOrder>(result =>
            [
                new KeyValuePair<string, string>("source", "result"),
                new KeyValuePair<string, string>("resultOnly", "yes")
            ]);

        var record = await WriteSingleAsync(
                declaration,
                Completion(MediationOutcome.Succeeded, new CreatedOrder("order-42", "minted")),
                scope => scope
                    .WithTarget("order-from-scope")
                    .WithReason("reason from scope")
                    .WithProperty("source", "scope"))
            .ConfigureAwait(false);

        record.TargetId.Should().Be("order-from-scope");
        record.Reason.Should().Be("reason from scope");
        record.Properties["source"].Should().Be("scope");
        record.Properties["resultOnly"].Should().Be("yes");
    }

    /// <summary>
    ///     Result properties with a missing or blank key are ignored, so they never reach the record.
    /// </summary>
    [Fact]
    public async Task Result_properties_with_a_blank_key_are_ignored()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithPropertiesFromResult<CreatedOrder>(result =>
            [
                new KeyValuePair<string, string>("source", "result"),
                new KeyValuePair<string, string>("  ", "ignored"),
                new KeyValuePair<string, string>(null!, "ignored"),
                new KeyValuePair<string, string>("orderId", result.Id)
            ]);

        var record = await WriteSingleAsync(
                declaration,
                Completion(MediationOutcome.Succeeded, new CreatedOrder("order-42", "minted")))
            .ConfigureAwait(false);

        record.Properties.Count.Should().Be(2);
        record.Properties.Should().ContainKey("source");
        record.Properties.Should().ContainKey("orderId");
        record.Properties.ContainsKey("  ").Should().BeFalse();
    }

    /// <summary>
    ///     A null or blank result selector result falls back to the selectors declared against the message.
    /// </summary>
    [Fact]
    public async Task A_blank_result_selector_result_falls_back_to_the_message_selectors()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithTargetFrom<ResultOrderCommand>(command => command.OrderId)
            .WithReasonFrom<ResultOrderCommand>(command => command.Justification)
            .WithTargetFromResult<CreatedOrder>(_ => "   ")
            .WithReasonFromResult<CreatedOrder>(_ => null);

        var record = await WriteSingleAsync(
                declaration,
                Completion(MediationOutcome.Succeeded, new CreatedOrder("order-42", "minted")))
            .ConfigureAwait(false);

        record.TargetId.Should().Be("order-from-message");
        record.Reason.Should().Be("justification from message");
    }

    /// <summary>
    ///     A successful mediation without a result never invokes the result selectors.
    /// </summary>
    [Fact]
    public async Task Result_selectors_do_not_run_without_a_result()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithTargetFrom<ResultOrderCommand>(command => command.OrderId)
            .WithReasonFrom<ResultOrderCommand>(command => command.Justification)
            .WithTargetFromResult<CreatedOrder>(_ => throw new InvalidOperationException("no result is present"))
            .WithReasonFromResult<CreatedOrder>(_ => throw new InvalidOperationException("no result is present"));

        var record = await WriteSingleAsync(
                declaration,
                Completion(MediationOutcome.Succeeded, result: null))
            .ConfigureAwait(false);

        record.TargetId.Should().Be("order-from-message");
        record.Reason.Should().Be("justification from message");
    }

    /// <summary>
    ///     A result of another type never reaches a typed result selector.
    /// </summary>
    [Fact]
    public async Task A_result_of_another_type_does_not_run_typed_result_selectors()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithTargetFrom<ResultOrderCommand>(command => command.OrderId)
            .WithTargetFromResult<CreatedOrder>(_ => throw new InvalidOperationException("wrong result type"))
            .WithPropertiesFromResult<CreatedOrder>(_ => throw new InvalidOperationException("wrong result type"));

        var record = await WriteSingleAsync(
                declaration,
                Completion(MediationOutcome.Succeeded, result: "order-42"))
            .ConfigureAwait(false);

        record.TargetId.Should().Be("order-from-message");
        record.Properties.Count.Should().Be(0);
    }

    /// <summary>
    ///     A required reason supplied by a result reason selector satisfies the requirement.
    /// </summary>
    [Fact]
    public async Task A_required_reason_is_satisfied_by_a_result_reason_selector()
    {
        var declaration = AuditDeclaration.Audited("orders.refund", reasonRequired: true)
            .WithReasonFromResult<ResultOrderCommand, CreatedOrder>((_, result) => result.Note);

        var record = await WriteSingleAsync(
                declaration,
                Completion(MediationOutcome.Succeeded, new CreatedOrder("refund-1", "duplicate charge")))
            .ConfigureAwait(false);

        record.Reason.Should().Be("duplicate charge");
    }

    /// <summary>
    ///     A required reason that stays blank after every selector still fails the record write.
    /// </summary>
    [Fact]
    public async Task A_required_reason_missing_from_a_result_selector_fails_the_write()
    {
        var declaration = AuditDeclaration.Audited("orders.refund", reasonRequired: true)
            .WithReasonFromResult<CreatedOrder>(_ => "   ");

        Func<Task> act = () => WriteSingleAsync(
            declaration,
            Completion(MediationOutcome.Succeeded, new CreatedOrder("refund-1", "duplicate charge")));

        await act.Should().ThrowAsync<AuditReasonMissingException>().ConfigureAwait(false);
    }

    /// <summary>
    ///     The pipeline decision reason wins over a reason projected from the result.
    /// </summary>
    [Fact]
    public async Task The_pipeline_reason_wins_over_a_result_reason_selector()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithReasonFrom<ResultOrderCommand>(command => command.Justification)
            .WithReasonFromResult<CreatedOrder>(result => result.Note);

        var record = await WriteSingleAsync(
                declaration,
                Completion(
                    MediationOutcome.Succeeded,
                    new CreatedOrder("order-42", "result reason"),
                    reason: "pipeline reason"))
            .ConfigureAwait(false);

        record.Reason.Should().Be("pipeline reason");
    }

    /// <summary>
    ///     Result selectors are never invoked when the scope already supplied the target and the reason.
    /// </summary>
    [Fact]
    public async Task Result_selectors_are_not_invoked_when_the_scope_supplied_the_values()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order")
            .WithTargetFromResult<CreatedOrder>(_ => throw new InvalidOperationException("the scope already spoke"))
            .WithReasonFromResult<CreatedOrder>(_ => throw new InvalidOperationException("the scope already spoke"));

        var record = await WriteSingleAsync(
                declaration,
                Completion(MediationOutcome.Succeeded, new CreatedOrder("order-42", "minted")),
                scope => scope.WithTarget("order-from-scope").WithReason("reason from scope"))
            .ConfigureAwait(false);

        record.TargetId.Should().Be("order-from-scope");
        record.Reason.Should().Be("reason from scope");
    }

    /// <summary>
    ///     Every result selector entry point rejects a null selector.
    /// </summary>
    [Fact]
    public void Null_result_selectors_throw()
    {
        var declaration = AuditDeclaration.Audited("orders.place-order");

        Action nullTarget = () => declaration.WithTargetFromResult<ResultOrderCommand, CreatedOrder>(null!);
        Action nullResultTarget = () => declaration.WithTargetFromResult<CreatedOrder>(null!);
        Action nullReason = () => declaration.WithReasonFromResult<ResultOrderCommand, CreatedOrder>(null!);
        Action nullResultReason = () => declaration.WithReasonFromResult<CreatedOrder>(null!);
        Action nullProperties = () =>
            declaration.WithPropertiesFromResult<ResultOrderCommand, CreatedOrder>(null!);
        Action nullResultProperties = () => declaration.WithPropertiesFromResult<CreatedOrder>(null!);

        nullTarget.Should().Throw<ArgumentNullException>();
        nullResultTarget.Should().Throw<ArgumentNullException>();
        nullReason.Should().Throw<ArgumentNullException>();
        nullResultReason.Should().Throw<ArgumentNullException>();
        nullProperties.Should().Throw<ArgumentNullException>();
        nullResultProperties.Should().Throw<ArgumentNullException>();
    }

    /// <summary>
    ///     Writes one record through the writer under test and returns the record the trail received.
    /// </summary>
    /// <param name="declaration">The declaration the registry resolves for the test message.</param>
    /// <param name="context">How the mediation ended.</param>
    /// <param name="pushScope">Pushes handler values through the scope, when the test needs them.</param>
    /// <returns>The single record written to the trail.</returns>
    private static async Task<AuditRecord> WriteSingleAsync(
        AuditedDeclaration declaration,
        MessageCompletionContext context,
        Action<IAuditScope>? pushScope = null)
    {
        var trail = new RecordingAuditTrail();
        var writer = new AuditRecordWriter(
            trail,
            new ResultSelectorMessageRegistry(declaration),
            new DefaultAuditOutcomeMapper(),
            TimeProvider.System);
        using var _ = AmbientExecutionContext.CreateScope(new FakeExecutionContext());

        if (pushScope is not null)
        {
            pushScope(new AmbientAuditScope());
        }

        await writer.WriteAsync(context).ConfigureAwait(false);

        return trail.Records.Should().ContainSingle().Subject;
    }

    /// <summary>
    ///     Builds a completion context for the test message with the given ending.
    /// </summary>
    /// <param name="outcome">How the mediation ended.</param>
    /// <param name="result">The result the mediation produced, when it produced one.</param>
    /// <param name="reason">The pipeline decision reason, when the ending carried one.</param>
    /// <param name="exception">The exception that ended the mediation, when one did.</param>
    /// <returns>The completion context.</returns>
    private static MessageCompletionContext Completion(
        MediationOutcome outcome,
        object? result,
        string? reason = null,
        Exception? exception = null)
    {
        return new MessageCompletionContext
        {
            Message = new ResultOrderCommand
            {
                OrderId = "order-from-message",
                Justification = "justification from message"
            },
            Outcome = outcome,
            MessageResult = result,
            Reason = reason,
            Exception = exception
        };
    }

    /// <summary>
    ///     A message registry that resolves the test message to the one declaration a test supplied.
    /// </summary>
    private sealed class ResultSelectorMessageRegistry : IMessageRegistry
    {
        /// <summary>
        ///     Gets the reader the registry delegates resolution to.
        /// </summary>
        private readonly FakeMessageReader _reader;

        /// <summary>
        ///     Initializes a new instance of the <see cref="ResultSelectorMessageRegistry" /> class.
        /// </summary>
        /// <param name="declaration">The declaration resolved for the test message.</param>
        public ResultSelectorMessageRegistry(AuditDeclaration declaration)
        {
            ArgumentNullException.ThrowIfNull(declaration);

            var metadata = new FakeMessageMetadata().Set(declaration);
            _reader = new FakeMessageReader().Add(typeof(ResultOrderCommand), metadata);
        }

        /// <inheritdoc />
        public IReadOnlyList<IHandlerDescriptor> Handlers => _reader.Handlers;

        /// <inheritdoc />
        public int Count => _reader.Count;

        /// <inheritdoc />
        [RequiresUnreferencedCode("The test registry does not register types.")]
        public void Register(Type type)
        {
            ArgumentNullException.ThrowIfNull(type);
            throw new NotSupportedException(
                "The test registry resolves one declared message type and does not register types.");
        }

        /// <inheritdoc />
        public bool TryAddDeclaration(MessageDeclarationItem declaration)
        {
            ArgumentNullException.ThrowIfNull(declaration);
            return false;
        }

        /// <inheritdoc />
        public IMessageDescriptor? Find(Type messageType)
        {
            ArgumentNullException.ThrowIfNull(messageType);
            return _reader.Find(messageType);
        }

        /// <inheritdoc />
        public IEnumerator<IMessageDescriptor> GetEnumerator()
        {
            return _reader.GetEnumerator();
        }

        /// <inheritdoc />
        IEnumerator IEnumerable.GetEnumerator()
        {
            return GetEnumerator();
        }
    }
}

/// <summary>
///     A command whose audit target and reason can be read off the message.
/// </summary>
internal sealed class ResultOrderCommand
{
    /// <summary>
    ///     Gets or sets the order identifier the message target selector reads.
    /// </summary>
    public string? OrderId { get; set; }

    /// <summary>
    ///     Gets or sets the justification the message reason selector reads.
    /// </summary>
    public string? Justification { get; set; }
}

/// <summary>
///     The result a handler returns after creating an order.
/// </summary>
internal sealed class CreatedOrder
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="CreatedOrder" /> class.
    /// </summary>
    /// <param name="id">The identifier of the created order.</param>
    /// <param name="note">The note carried with the created order.</param>
    public CreatedOrder(string id, string note)
    {
        Id = id;
        Note = note;
    }

    /// <summary>
    ///     Gets the identifier of the created order.
    /// </summary>
    public string Id { get; }

    /// <summary>
    ///     Gets the note carried with the created order.
    /// </summary>
    public string Note { get; }
}
