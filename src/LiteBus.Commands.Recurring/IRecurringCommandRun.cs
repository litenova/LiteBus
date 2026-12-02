using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Commands.Recurring;

/// <summary>
///     Runs one registered recurring background service when its occurrence is due at a supplied instant.
/// </summary>
/// <remarks>
///     The non-generic contract lets the aggregate <see cref="IRecurringCommandRunner" /> enumerate recurring
///     registrations whose closed background-service types differ.
/// </remarks>
internal interface IRecurringCommandRun
{
    /// <summary>
    ///     Runs this registration once when its next occurrence is no later than <paramref name="now" />.
    /// </summary>
    /// <param name="now">The current instant, read once by the aggregate runner for every registration.</param>
    /// <param name="cancellationToken">A token that stops the run and any send in progress.</param>
    /// <returns>A task that completes when this registration has run or has been found not due.</returns>
    Task RunDueOnceAsync(DateTimeOffset now, CancellationToken cancellationToken);
}
