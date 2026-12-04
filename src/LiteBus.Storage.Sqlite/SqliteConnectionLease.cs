using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Holds an open <see cref="SqliteConnection" /> borrowed from <see cref="SqliteConnectionFactory" />, disposing
///     owned connections and releasing single-connection synchronization locks when disposed.
/// </summary>
public sealed class SqliteConnectionLease : IAsyncDisposable, IDisposable
{
    /// <summary>
    ///     Indicates whether this lease owns and must dispose <see cref="Connection" />.
    /// </summary>
    private readonly bool _ownsConnection;

    /// <summary>
    ///     An optional lock held while using a shared connection.
    /// </summary>
    private readonly SemaphoreSlim? _lockToRelease;

    /// <summary>
    ///     Tracks whether this lease has already been disposed.
    /// </summary>
    private bool _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteConnectionLease" /> class.
    /// </summary>
    /// <param name="connection">The open SQLite connection.</param>
    /// <param name="ownsConnection"><see langword="true" /> when disposing the lease should dispose the connection.</param>
    /// <param name="lockToRelease">An optional synchronization lock to release on disposal.</param>
    internal SqliteConnectionLease(
        SqliteConnection connection,
        bool ownsConnection,
        SemaphoreSlim? lockToRelease)
    {
        ArgumentNullException.ThrowIfNull(connection);
        Connection = connection;
        _ownsConnection = ownsConnection;
        _lockToRelease = lockToRelease;
    }

    /// <summary>
    ///     Gets the open SQLite connection for this operation.
    /// </summary>
    public SqliteConnection Connection { get; }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (_ownsConnection)
            {
                await Connection.DisposeAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _lockToRelease?.Release();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (_ownsConnection)
            {
                Connection.Dispose();
            }
        }
        finally
        {
            _lockToRelease?.Release();
        }
    }
}
