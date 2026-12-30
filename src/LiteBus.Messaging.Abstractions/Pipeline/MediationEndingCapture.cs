using System;
using System.Collections.Generic;
using System.ComponentModel;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Carries how a mediation ended back to a <c>Try</c> mediator caller as a value.
/// </summary>
/// <remarks>
///     Placed in <see cref="IExecutionContext.Items" /> under <see cref="ItemKey" /> by a <c>Try</c>
///     method and filled in by the mediation strategy from its decision. The outcome is not read from
///     an exception because a registered <see cref="IMessageRefusalMapper{TMessage, TMessageResult}" />
///     returns a mapped value and no exception. Framework hook: public because mediation strategies
///     and semantic mediators are separate assemblies. Applications should not name this type.
/// </remarks>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class MediationEndingCapture
{
    /// <summary>
    ///     The execution-context item key the capture is passed under.
    /// </summary>
    public const string ItemKey = "__LiteBus.Mediation.Ending";

    /// <summary>
    ///     How the mediation ended. Default is <see cref="MediationOutcome.Succeeded" />.
    /// </summary>
    public MediationOutcome Outcome { get; set; } = MediationOutcome.Succeeded;

    /// <summary>
    ///     Why the pipeline stopped, when it stopped. <see langword="null" /> otherwise.
    /// </summary>
    public string? Reason { get; set; }

    /// <summary>
    ///     Machine-readable code supplied by the decision, or <see langword="null" /> when none was supplied.
    /// </summary>
    public string? Code { get; set; }

    /// <summary>
    ///     Validation failures collected for this mediation. Empty by default.
    /// </summary>
    public IReadOnlyList<ValidationFailure> Failures { get; set; } = [];

    /// <summary>
    ///     Pre-stages that ran in this mediation, in the order they ran.
    /// </summary>
    /// <remarks>
    ///     Recorded by the stage runner through <see cref="RecordStage" />. Empty unless a caller
    ///     installed this capture. Lets a test assert which stages ran.
    /// </remarks>
    public List<PreStage> StagesRun { get; } = [];

    /// <summary>
    ///     Handler type that stopped the mediation, or <see langword="null" /> when none did.
    /// </summary>
    public Type? DecidedBy { get; set; }

    /// <summary>
    ///     Records a pipeline decision ending into the installed capture, when one is present.
    /// </summary>
    /// <param name="executionContext">Execution context the mediation ran under.</param>
    /// <param name="decision">Decision that stopped the pipeline.</param>
    /// <remarks>
    ///     No-op when no capture is installed. Only a <c>Try</c> call installs one.
    /// </remarks>
    public static void Record(IExecutionContext executionContext, PipelineDecision decision)
    {
        if (Find(executionContext) is not { } capture)
        {
            return;
        }

        capture.Outcome = decision.Outcome;
        capture.Reason = decision.Reason;
        capture.Code = decision.Code;
        capture.Failures = decision.Failures;
        capture.DecidedBy = decision.DecidedBy;
    }

    /// <summary>
    ///     Records a classifier refusal ending into the installed capture, when one is present.
    /// </summary>
    /// <param name="executionContext">Execution context the mediation ran under.</param>
    /// <param name="refusal">Refusal returned by the classifier.</param>
    /// <remarks>
    ///     No-op when no capture is installed. Only a <c>Try</c> call installs one.
    /// </remarks>
    public static void Record(IExecutionContext executionContext, Refusal refusal)
    {
        if (Find(executionContext) is not { } capture)
        {
            return;
        }

        capture.Outcome = refusal.Outcome;
        capture.Reason = refusal.Reason;
        capture.Code = refusal.Code;
        capture.Failures = [];
        capture.DecidedBy = null;
    }

    /// <summary>
    ///     Appends <paramref name="stage" /> to the installed capture's stage list, when one is present.
    /// </summary>
    /// <param name="executionContext">Execution context the mediation is running under.</param>
    /// <param name="stage">Pre-stage that ran.</param>
    /// <remarks>
    ///     No-op when no capture is installed. Only a <c>Try</c> call installs one.
    /// </remarks>
    public static void RecordStage(IExecutionContext executionContext, PreStage stage)
    {
        Find(executionContext)?.StagesRun.Add(stage);
    }

    private static MediationEndingCapture? Find(IExecutionContext executionContext)
    {
        return executionContext.Items.TryGetValue(ItemKey, out var stored)
            ? stored as MediationEndingCapture
            : null;
    }
}
