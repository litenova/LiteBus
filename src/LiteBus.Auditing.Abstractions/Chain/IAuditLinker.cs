using System;
using System.Threading;
using System.Threading.Tasks;

namespace LiteBus.Auditing.Abstractions;

/// <summary>
///     Assigns hash-chain positions to staged audit records that committed unlinked.
/// </summary>
/// <remarks>
///     <para>
///         When auditing runs in <see cref="AuditLink.AfterCommit" /> mode, successful records link right after their
///         unit of work commits, while out-of-band records (denials, failures, cancellations, and invalid messages) or
///         records left behind by a crash wait for a sweep.
///     </para>
///     <para>
///         Resolve this service from the container in maintenance jobs or deterministic tests with background services
///         disabled to link pending records explicitly without reflection.
///     </para>
/// </remarks>
public interface IAuditLinker
{
    /// <summary>
    ///     Links every pending staged record of a segment in commit order.
    /// </summary>
    /// <param name="segment">The segment to link.</param>
    /// <param name="cancellationToken">The token used to cancel the linking.</param>
    /// <returns>A task representing the asynchronous linking.</returns>
    ValueTask LinkPendingAsync(string segment, CancellationToken cancellationToken = default);

    /// <summary>
    ///     Links staged records across all segments that have waited longer than <paramref name="olderThan" />.
    /// </summary>
    /// <param name="olderThan">
    ///     Only records staged longer ago than this duration are linked. Pass <see cref="TimeSpan.Zero" /> to link
    ///     every pending staged record immediately.
    /// </param>
    /// <param name="cancellationToken">The token used to cancel the sweep.</param>
    /// <returns>The number of records linked.</returns>
    ValueTask<int> SweepAsync(TimeSpan olderThan = default, CancellationToken cancellationToken = default);
}
