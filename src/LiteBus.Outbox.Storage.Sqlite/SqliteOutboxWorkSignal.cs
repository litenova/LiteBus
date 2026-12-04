using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Messaging.Abstractions;
using LiteBus.Outbox.Abstractions;
using LiteBus.Storage.Sqlite.Stores;

namespace LiteBus.Outbox.Storage.Sqlite;

/// <summary>
///     Coordinates in-process wakeup signals for the SQLite outbox processor and falls back to polling delays.
/// </summary>
public sealed class SqliteOutboxWorkSignal : IOutboxWorkSignal, IUnitOfWorkCommitListener, IDisposable
{
    /// <summary>
    ///     The shared in-process SQLite work signal wrapped by this adapter.
    /// </summary>
    private readonly SqliteWorkSignal _inner = new();

    /// <summary>
    ///     Signals any waiting outbox processor loop that new work was persisted.
    /// </summary>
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
