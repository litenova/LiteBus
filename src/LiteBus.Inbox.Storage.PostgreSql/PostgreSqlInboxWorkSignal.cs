using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Inbox.Abstractions;
using LiteBus.Storage.PostgreSql.Stores;
using Npgsql;

namespace LiteBus.Inbox.Storage.PostgreSql;

/// <summary>
///     Listens for PostgreSQL <c>NOTIFY</c> events on the inbox work channel and falls back to polling delays.
/// </summary>
public sealed class PostgreSqlInboxWorkSignal : IInboxWorkSignal, IDisposable
{
    private readonly PostgreSqlWorkSignal _inner;

    /// <summary>
    ///     Creates a signal that listens on the inbox NOTIFY channel.
    /// </summary>
    /// <param name="dataSource">The data source the listener connection opens from.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    public PostgreSqlInboxWorkSignal(NpgsqlDataSource dataSource)
    {
        _inner = new PostgreSqlWorkSignal(dataSource, PostgreSqlInboxNotifyChannel.ChannelName);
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

    /// <inheritdoc />
    public Task WaitForWorkOrDelayAsync(TimeSpan pollInterval, CancellationToken cancellationToken = default)
    {
        return _inner.WaitForWorkOrDelayAsync(pollInterval, cancellationToken);
    }
}
