using System;
using System.ComponentModel;
using System.Threading.Tasks;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Ties the lifetime of a module's <see cref="SqliteConnectionFactory" /> to the dependency container that built the
///     module.
/// </summary>
/// <typeparam name="TModule">
///     The module that registered the connection factory. Each SQLite module registers its own owner so inbox,
///     outbox, audit, command, recurring, and saga modules stay independent in one container.
/// </typeparam>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class SqliteDatabaseOwner<TModule> : IAsyncDisposable, IDisposable
{
    private readonly bool _ownsFactory;

    /// <summary>
    ///     Creates an owner that disposes <paramref name="connectionFactory" /> only when <paramref name="ownsFactory" /> is <see langword="true" />.
    /// </summary>
    /// <param name="connectionFactory">The connection factory used by the module.</param>
    /// <param name="ownsFactory">
    ///     <see langword="true" /> when the module created <paramref name="connectionFactory" /> and must dispose it;
    ///     <see langword="false" /> when the application supplied it.
    /// </param>
    /// <exception cref="ArgumentNullException"><paramref name="connectionFactory" /> is <see langword="null" />.</exception>
    public SqliteDatabaseOwner(SqliteConnectionFactory connectionFactory, bool ownsFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ConnectionFactory = connectionFactory;
        _ownsFactory = ownsFactory;
    }

    /// <summary>
    ///     Connection factory the module's stores use.
    /// </summary>
    public SqliteConnectionFactory ConnectionFactory { get; }

    /// <inheritdoc />
    public ValueTask DisposeAsync()
    {
        return _ownsFactory ? ConnectionFactory.DisposeAsync() : ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        if (_ownsFactory)
        {
            ConnectionFactory.Dispose();
        }
    }
}
