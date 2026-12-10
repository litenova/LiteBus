using System;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Builds the mediation cause stamped on every recurring send.
/// </summary>
/// <remarks>
///     A recurring pass is work the library starts itself, so each send runs as a root mediation under
///     <see cref="MediationCauseSource.RecurringSchedule" />. The correlation identifier is the registration's
///     loop name, stable for the life of the registration, and the causation identifier is the occurrence key of
///     the scheduled instant that fired the pass, so every send of one occurrence carries the same cause and
///     observers can join the sends of one occurrence together.
/// </remarks>
internal static class RecurringScheduleCause
{
    /// <summary>
    ///     Creates the cause identifying the recurring occurrence that fired one send.
    /// </summary>
    /// <param name="loopName">The name identifying this recurring registration.</param>
    /// <param name="tenantId">The tenant the send runs for, or <see langword="null" /> for a loop without tenants.</param>
    /// <param name="scheduledAt">The scheduled instant that fired the send.</param>
    /// <param name="occurrenceKey">The port that builds the stable key identifying one scheduled occurrence.</param>
    /// <returns>The cause stamped on the send's mediation settings.</returns>
    /// <exception cref="ArgumentException"><paramref name="loopName" /> is <see langword="null" /> or whitespace.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="occurrenceKey" /> is <see langword="null" />.</exception>
    public static MediationCause Create(
        string loopName,
        string? tenantId,
        DateTimeOffset scheduledAt,
        IRecurringOccurrenceKey occurrenceKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(loopName);
        ArgumentNullException.ThrowIfNull(occurrenceKey);

        return new MediationCause(
            loopName,
            occurrenceKey.CreateKey(loopName, tenantId, scheduledAt),
            MediationCauseSource.RecurringSchedule);
    }
}
