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
    /// <summary>
    ///     Indicates whether this owner disposes <see cref="ConnectionFactory" /> when disposed.
    /// </summary>
    private readonly bool _ownsFactory;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteDatabaseOwner{TModule}" /> class.
    /// </summary>
    /// <param name="connectionFactory">The connection factory used by the module.</param>
    /// <param name="ownsFactory">
    ///     <see langword="true" /> when the module created <paramref name="connectionFactory" /> and must dispose it;
    ///     <see langword="false" /> when the application supplied it.
    /// </param>
    public SqliteDatabaseOwner(SqliteConnectionFactory connectionFactory, bool ownsFactory)
    {
        ArgumentNullException.ThrowIfNull(connectionFactory);
        ConnectionFactory = connectionFactory;
        _ownsFactory = ownsFactory;
    }

    /// <summary>
    ///     Gets the SQLite connection factory used by the module's stores.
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
