using System;
using LiteBus.Inbox.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Inbox;

/// <summary>
///     Tracks inbox retention cleanup outcomes for operator diagnostics.
/// </summary>
public sealed class InboxRetentionCoordinator
{
    private readonly InboxCleanupHostOptions _hostOptions;

    private readonly object _sync = new();

    private int _lastDeletedCount;

    private string? _lastError;

    private DateTimeOffset? _lastRunAt;

    /// <summary>
    ///     Creates a coordinator that tracks cleanup outcomes for the configured retention options.
    /// </summary>
    /// <param name="hostOptions">Loop timing and retention options for cleanup.</param>
    /// <exception cref="ArgumentNullException"><paramref name="hostOptions" /> is <see langword="null" />.</exception>
    public InboxRetentionCoordinator(InboxCleanupHostOptions hostOptions)
    {
        ArgumentNullException.ThrowIfNull(hostOptions);
        _hostOptions = hostOptions;
    }

    /// <summary>
    ///     Records a successful retention cleanup pass.
    /// </summary>
    /// <param name="deletedCount">The number of rows deleted.</param>
    /// <param name="runAt">The UTC timestamp when the pass completed.</param>
    public void RecordSuccess(int deletedCount, DateTimeOffset runAt)
    {
        lock (_sync)
        {
            _lastRunAt = runAt;
            _lastDeletedCount = deletedCount;
            _lastError = null;
        }
    }

    /// <summary>
    ///     Records a failed retention cleanup pass.
    /// </summary>
    /// <param name="errorMessage">The failure message recorded in the retention status.</param>
    /// <param name="runAt">The UTC timestamp when the pass failed.</param>
    public void RecordFailure(string errorMessage, DateTimeOffset runAt)
    {
        lock (_sync)
        {
            _lastRunAt = runAt;
            _lastError = errorMessage;
        }
    }

    /// <summary>
    ///     Returns the current retention status snapshot.
    /// </summary>
    /// <returns>The configured policy and most recent cleanup outcome.</returns>
    public RetentionRunStatus GetStatus()
    {
        lock (_sync)
        {
            return new RetentionRunStatus(
                _hostOptions.Enabled,
                _hostOptions.Retention,
                _hostOptions.Interval,
                _lastRunAt,
                _lastDeletedCount,
                _lastError);
        }
    }
}
