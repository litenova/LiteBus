using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Messaging.Abstractions;
using LiteBus.Storage.Sqlite.Stores;

namespace LiteBus.Inbox.Storage.Sqlite;

/// <summary>
///     Coordinates in-process wakeup notifications for SQLite inbox processors and falls back to polling delays.
/// </summary>
/// <remarks>
///     Wraps <see cref="SqliteWorkSignal" /> to wake the inbox processor immediately when envelopes are persisted
///     directly through <see cref="SqliteInboxStore" /> or when an ambient mediation unit of work commits via
///     <see cref="IUnitOfWorkCommitListener.OnCommittedAsync" />.
/// </remarks>
public sealed class SqliteInboxWorkSignal : IInboxWorkSignal, IUnitOfWorkCommitListener, IDisposable
{
    private readonly SqliteWorkSignal _inner;

    /// <summary>
    ///     Creates a work signal that wakes SQLite inbox processors when work is committed in-process.
    /// </summary>
    public SqliteInboxWorkSignal()
    {
        _inner = new SqliteWorkSignal();
    }

    /// <summary>
    ///     Signals waiting inbox processors that new work was committed.
    /// </summary>
    /// <remarks>
    ///     A call after disposal is ignored instead of faulting the caller.
    /// </remarks>
    public void Signal()
    {
        _inner.Signal();
    }

    /// <inheritdoc />
    public Task OnCommittedAsync(CancellationToken cancellationToken = default)
    {
        _inner.Signal();
        return Task.CompletedTask;
    }

    /// <inheritdoc />
    public Task WaitForWorkOrDelayAsync(TimeSpan pollInterval, CancellationToken cancellationToken = default)
    {
        return _inner.WaitForWorkOrDelayAsync(pollInterval, cancellationToken);
    }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        return _inner.DisposeAsync();
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _inner.Dispose();
    }
}
