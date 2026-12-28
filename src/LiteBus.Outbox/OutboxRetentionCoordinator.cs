using System;
using LiteBus.Outbox.Abstractions;
using LiteBus.Runtime.Abstractions.Diagnostics;

namespace LiteBus.Outbox;

/// <summary>
///     Tracks outbox retention cleanup outcomes for operator diagnostics.
/// </summary>
public sealed class OutboxRetentionCoordinator
{
    private readonly OutboxCleanupHostOptions _hostOptions;

    private readonly object _sync = new();

    private int _lastDeletedCount;

    private string? _lastError;

    private DateTimeOffset? _lastRunAt;

    /// <summary>
    ///     Initializes a new instance of the <see cref="OutboxRetentionCoordinator" /> class.
    /// </summary>
    /// <param name="hostOptions">The loop timing and retention options for cleanup.</param>
    public OutboxRetentionCoordinator(OutboxCleanupHostOptions hostOptions)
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
    /// <param name="errorMessage">The error summary.</param>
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
