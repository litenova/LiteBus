using LiteBus.Commands.Abstractions;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Sample.Commands;

/// <summary>
///     Skips a payment the sample ledger has already recorded as processed.
/// </summary>
/// <remarks>
///     <para>
///         A shortcut answers one question: is this already done. Nothing was refused, so the mediation reports
///         <see cref="MediationOutcome.Answered" /> and an audit trail records a success. Recording a replayed
///         payment as a refusal would put an entry in the denial list that never happened.
///     </para>
///     <para>
///         The shortcut runs after the guard and validator stages and before the pre-handler stage, so a replay
///         that is allowed and well-formed skips pre-handler enrichment and the main handler. It answers only
///         when the ledger already holds the payment; it claims nothing before the main handler runs, so a
///         handler fault leaves no record for a later replay to answer from.
///     </para>
/// </remarks>
public sealed class SkipAppliedPaymentShortcut : ICommandShortcut<ProcessPaymentCommand>
{
    /// <summary>
    ///     The sample payment state store the shortcut reads.
    /// </summary>
    private readonly PaymentLedger _ledger;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SkipAppliedPaymentShortcut" /> class.
    /// </summary>
    /// <param name="ledger">The sample payment state store the shortcut reads.</param>
    public SkipAppliedPaymentShortcut(PaymentLedger ledger)
    {
        ArgumentNullException.ThrowIfNull(ledger);

        _ledger = ledger;
    }

    /// <inheritdoc />
    public Task<Shortcut> TryAnswerAsync(ProcessPaymentCommand message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);

        return Task.FromResult(_ledger.Find(message.PaymentId) is not null
            ? Shortcut.Answer("the payment was already applied")
            : Shortcut.None);
    }
}
