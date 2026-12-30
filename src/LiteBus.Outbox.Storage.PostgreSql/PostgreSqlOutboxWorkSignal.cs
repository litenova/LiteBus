using System;
using System.Threading;
using System.Threading.Tasks;
using LiteBus.Outbox.Abstractions;
using LiteBus.Storage.PostgreSql.Stores;
using Npgsql;

namespace LiteBus.Outbox.Storage.PostgreSql;

/// <summary>
///     Listens for PostgreSQL <c>NOTIFY</c> events on the outbox work channel and falls back to polling delays.
/// </summary>
public sealed class PostgreSqlOutboxWorkSignal : IOutboxWorkSignal, IDisposable
{
    private readonly PostgreSqlWorkSignal _inner;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlOutboxWorkSignal" /> that listens on the outbox notification channel.
    /// </summary>
    /// <param name="dataSource">The PostgreSQL data source the listener connection opens from.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    public PostgreSqlOutboxWorkSignal(NpgsqlDataSource dataSource)
    {
        _inner = new PostgreSqlWorkSignal(dataSource, PostgreSqlOutboxNotifyChannel.ChannelName);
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
