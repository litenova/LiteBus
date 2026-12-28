using LiteBus.Messaging.Abstractions;

namespace LiteBus.Extensions.AspNetCore;

/// <summary>
///     Maps a mediation outcome to the lowercase slug used in outcome-derived problem types.
/// </summary>
internal static class MediationOutcomeSlug
{
    internal static string ToSlug(MediationOutcome outcome)
    {
        return outcome switch
        {
            MediationOutcome.Succeeded => "succeeded",
            MediationOutcome.Answered => "answered",
            MediationOutcome.Denied => "denied",
            MediationOutcome.Failed => "failed",
            MediationOutcome.Canceled => "canceled",
            MediationOutcome.Invalid => "invalid",
            _ => outcome.ToString("G"),
        };
    }
}
