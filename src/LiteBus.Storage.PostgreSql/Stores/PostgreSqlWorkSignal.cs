using System;
using System.Data;
using System.Threading;
using System.Threading.Tasks;
using Npgsql;

namespace LiteBus.Storage.PostgreSql.Stores;

/// <summary>
///     Listens for PostgreSQL <c>NOTIFY</c> events on a work channel and falls back to polling delays.
/// </summary>
public sealed class PostgreSqlWorkSignal : IAsyncDisposable, IDisposable
{
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(1);

    private readonly string _channelName;

    private readonly NpgsqlDataSource _dataSource;

    private readonly IPostgreSqlSchemaLogger _logger;

    private readonly SemaphoreSlim _listenerGate = new(1, 1);

    private readonly object _listenerConnectionSync = new();

    private readonly object _listenerLoopSync = new();

    private readonly SemaphoreSlim _signal = new(0, int.MaxValue);

    private bool _disposed;

    private NpgsqlConnection? _listenerConnection;

    private CancellationTokenSource? _listenerLoopCts;

    private Task? _listenerLoopTask;

    /// <summary>
    ///     Creates a <see cref="PostgreSqlWorkSignal" /> that listens on <paramref name="channelName" />.
    /// </summary>
    /// <param name="dataSource">The PostgreSQL data source the listener connection opens from.</param>
    /// <param name="channelName">The notification channel name used by insert triggers.</param>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="channelName" /> is null, empty, or whitespace.</exception>
    public PostgreSqlWorkSignal(NpgsqlDataSource dataSource, string channelName)
        : this(dataSource, channelName, logger: null)
    {
    }

    /// <summary>
    ///     Creates a <see cref="PostgreSqlWorkSignal" /> that listens on <paramref name="channelName" /> and reports
    ///     listener failures through <paramref name="logger" />.
    /// </summary>
    /// <param name="dataSource">The PostgreSQL data source the listener connection opens from.</param>
    /// <param name="channelName">The notification channel name used by insert triggers.</param>
    /// <param name="logger">
    ///     Logger that receives listener loop failures at warning level and the first successful wait after a
    ///     failure at information level, or <see langword="null" /> to run the listener loop silently through
    ///     <see cref="NullPostgreSqlSchemaLogger.Instance" />.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="dataSource" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException"><paramref name="channelName" /> is null, empty, or whitespace.</exception>
    public PostgreSqlWorkSignal(NpgsqlDataSource dataSource, string channelName, IPostgreSqlSchemaLogger? logger)
    {
        ArgumentNullException.ThrowIfNull(dataSource);
        _dataSource = dataSource;
        ArgumentException.ThrowIfNullOrWhiteSpace(channelName);
        _channelName = channelName;
        _logger = logger ?? NullPostgreSqlSchemaLogger.Instance;
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Disposal is idempotent. The two semaphores are not disposed: a processor can still be inside
    ///     <see cref="WaitForWorkOrDelayAsync" /> when the container disposes this signal, and disposing a
    ///     <see cref="SemaphoreSlim" /> under a waiter turns an orderly shutdown into an <see cref="ObjectDisposedException" />.
    ///     Neither semaphore exposes its wait handle, so it holds no unmanaged resource to release.
    /// </remarks>
    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? listenerLoopCts;
        Task? listenerLoopTask;

        lock (_listenerLoopSync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            listenerLoopCts = _listenerLoopCts;
            listenerLoopTask = _listenerLoopTask;
            _listenerLoopCts = null;
            _listenerLoopTask = null;
        }

        if (listenerLoopCts is not null)
        {
            await listenerLoopCts.CancelAsync().ConfigureAwait(false);
        }

        if (listenerLoopTask is not null)
        {
#pragma warning disable CA1031 // Disposal must not fail: the listener loop can fault with a BCL transport exception racing shutdown.
            try
            {
                await listenerLoopTask.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // The listener loop's last-resort catch is filtered on cancellation, so an exception raised after
                // cancellation was requested faults the task instead of looping. Disposal still has to close the
                // listener connection and wake waiters, so the fault is swallowed here.
            }
#pragma warning restore CA1031
        }

        listenerLoopCts?.Dispose();

        // Taking the startup gate waits out a listener startup already in progress, so the connection it publishes is
        // the one disposed here; a startup that acquires the gate afterwards sees the disposed flag and opens nothing.
        await _listenerGate.WaitAsync().ConfigureAwait(false);

        try
        {
            var connection = TakeListenerConnection();

            if (connection is not null)
            {
                DetachListenerConnection(connection);
                await connection.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _listenerGate.Release();
        }

        // Wake a processor blocked on the signal so it observes shutdown instead of waiting out its poll interval.
        ReleaseSignal();
    }

    /// <inheritdoc />
    /// <remarks>
    ///     Containers that are disposed synchronously call this overload. It blocks on <see cref="DisposeAsync" />, which
    ///     only cancels the listener loop and closes one connection.
    /// </remarks>
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    /// <summary>
    ///     Waits until work arrives on the notification channel or the polling interval elapses.
    /// </summary>
    /// <param name="pollInterval">The maximum delay before returning when no notification arrives.</param>
    /// <param name="cancellationToken">Cancels the wait before work is signaled or the poll interval expires.</param>
    /// <returns>A task that completes when work is signaled or the poll interval expires.</returns>
    public async Task WaitForWorkOrDelayAsync(TimeSpan pollInterval, CancellationToken cancellationToken = default)
    {
        if (!EnsureListenerLoopStarted())
        {
            // Disposed: the listener is gone, so fall back to the polling delay a processor still draining can use.
            await Task.Delay(pollInterval > TimeSpan.Zero ? pollInterval : Timeout.InfiniteTimeSpan, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await EnsureListenerStartedAsync(cancellationToken).ConfigureAwait(false);

        if (pollInterval <= TimeSpan.Zero)
        {
            await _signal.WaitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }

        await _signal.WaitAsync(pollInterval, cancellationToken).ConfigureAwait(false);
    }

    private bool EnsureListenerLoopStarted()
    {
        lock (_listenerLoopSync)
        {
            if (_disposed)
            {
                return false;
            }

            if (_listenerLoopTask is not null)
            {
                return true;
            }

            _listenerLoopCts = new CancellationTokenSource();
            _listenerLoopTask = RunListenerLoopAsync(_listenerLoopCts.Token);
            return true;
        }
    }

    /// <summary>
    ///     Blocks on <c>WaitAsync</c> and reconnects when the listener connection breaks.
    /// </summary>
    /// <remarks>
    ///     The listener loop catches <see cref="Exception" /> after broker-specific failures because
    ///     notification wait can surface BCL exceptions that are not typed as <see cref="NpgsqlException" />.
    ///     Every failure the loop catches is logged through <see cref="_logger" /> with the channel name before
    ///     the reconnect delay, and the first successful wait after a failure logs the reconnect, so a
    ///     permanently broken <c>LISTEN</c> connection is visible instead of looping silently until processors
    ///     degrade to polling timeouts.
    /// </remarks>
    /// <param name="cancellationToken">Cancels the listener loop when disposal begins.</param>
    /// <returns>A task that represents the listener loop.</returns>
    private async Task RunListenerLoopAsync(CancellationToken cancellationToken)
    {
        var listenerFaulted = false;

        while (!cancellationToken.IsCancellationRequested)
        {
            NpgsqlConnection? connection = null;

            try
            {
                await EnsureListenerStartedAsync(cancellationToken).ConfigureAwait(false);

                connection = GetListenerConnection();

                if (connection is null)
                {
                    try
                    {
                        await Task.Delay(ReconnectDelay, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        break;
                    }

                    continue;
                }

                await connection.WaitAsync(cancellationToken).ConfigureAwait(false);
                ReleaseSignal();

                if (listenerFaulted)
                {
                    listenerFaulted = false;
                    _logger.Log(
                        PostgreSqlSchemaLogLevel.Information,
                        $"PostgreSQL work signal listener on channel '{_channelName}' reconnected and resumed listening.",
                        exception: null);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (ObjectDisposedException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (NpgsqlException exception)
            {
                listenerFaulted = true;
                _logger.Log(
                    PostgreSqlSchemaLogLevel.Warning,
                    $"PostgreSQL work signal listener on channel '{_channelName}' failed and will reconnect after a delay.",
                    exception);
                InvalidateListenerConnection(connection);

                try
                {
                    await Task.Delay(ReconnectDelay, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
            }
#pragma warning disable CA1031 // Last-resort boundary: listener failures can surface as BCL exceptions outside NpgsqlException.
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                listenerFaulted = true;
                _logger.Log(
                    PostgreSqlSchemaLogLevel.Warning,
                    $"PostgreSQL work signal listener on channel '{_channelName}' failed and will reconnect after a delay.",
                    exception);
                InvalidateListenerConnection(connection);

                try
                {
                    await Task.Delay(ReconnectDelay, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
            }
#pragma warning restore CA1031
        }
    }

    /// <summary>
    ///     Builds the <c>LISTEN</c> command text for a work channel name.
    /// </summary>
    /// <param name="channelName">The notification channel name.</param>
    /// <returns>The <c>LISTEN</c> command with the quoted channel name.</returns>
    internal static string BuildListenCommand(string channelName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(channelName);

        return $"LISTEN {PostgreSqlIdentifier.Quote(channelName)}";
    }

    private async Task EnsureListenerStartedAsync(CancellationToken cancellationToken)
    {
        if (GetListenerConnection() is { State: ConnectionState.Open })
        {
            return;
        }

        await _listenerGate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (Volatile.Read(ref _disposed))
            {
                return;
            }

            var existingConnection = GetListenerConnection();

            if (existingConnection is { State: ConnectionState.Open })
            {
                return;
            }

            existingConnection = TakeListenerConnection(existingConnection);

            if (existingConnection is not null)
            {
                DetachListenerConnection(existingConnection);
                await existingConnection.DisposeAsync().ConfigureAwait(false);
            }

            var connection = await _dataSource.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            connection.Notification += OnNotification;
            connection.StateChange += OnListenerConnectionStateChange;

            try
            {
                using var command = connection.CreateCommand();
                command.CommandText = BuildListenCommand(_channelName);
                await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
                SetListenerConnection(connection);
            }
            catch
            {
                DetachListenerConnection(connection);
                await connection.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _listenerGate.Release();
        }
    }

    private void OnNotification(object? sender, NpgsqlNotificationEventArgs e)
    {
        ReleaseSignal();
    }

    private void OnListenerConnectionStateChange(object? sender, StateChangeEventArgs e)
    {
        if (e.CurrentState is not (ConnectionState.Closed or ConnectionState.Broken))
        {
            return;
        }

        if (sender is NpgsqlConnection connection)
        {
            InvalidateListenerConnection(connection);
        }
    }

    private void InvalidateListenerConnection(NpgsqlConnection? expectedConnection)
    {
        if (expectedConnection is null)
        {
            return;
        }

        var connection = TakeListenerConnection(expectedConnection);

        if (connection is null)
        {
            return;
        }

        DetachListenerConnection(connection);

        try
        {
            connection.Dispose();
        }
        finally
        {
            ReleaseSignal();
        }
    }

    private NpgsqlConnection? GetListenerConnection()
    {
        lock (_listenerConnectionSync)
        {
            return _listenerConnection;
        }
    }

    private void SetListenerConnection(NpgsqlConnection connection)
    {
        lock (_listenerConnectionSync)
        {
            _listenerConnection = connection;
        }
    }

    private NpgsqlConnection? TakeListenerConnection(NpgsqlConnection? expectedConnection = null)
    {
        lock (_listenerConnectionSync)
        {
            if (_listenerConnection is null ||
                expectedConnection is not null && !ReferenceEquals(_listenerConnection, expectedConnection))
            {
                return null;
            }

            var connection = _listenerConnection;
            _listenerConnection = null;
            return connection;
        }
    }

    private void DetachListenerConnection(NpgsqlConnection connection)
    {
        connection.Notification -= OnNotification;
        connection.StateChange -= OnListenerConnectionStateChange;
    }

    private void ReleaseSignal()
    {
        try
        {
            _signal.Release();
        }
        catch (ObjectDisposedException)
        {
            // The work signal is shutting down.
        }
    }
}
