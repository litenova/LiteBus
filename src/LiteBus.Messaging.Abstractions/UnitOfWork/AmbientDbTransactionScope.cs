using System;
using System.Data.Common;
using System.Threading;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Tracks an active outer relational database transaction across nested asynchronous execution flows so
///     provider-agnostic storage adapters can enlist on the caller's connection and transaction without referencing
///     a concrete database driver package.
/// </summary>
public sealed class AmbientDbTransactionScope : IDisposable
{
    /// <summary>
    ///     Restores the previous ambient database transaction scope when this scope deactivates.
    /// </summary>
    private readonly Action _restoreAmbient;

    /// <summary>
    ///     Non-zero while this scope is active and accepts enlisted work.
    /// </summary>
    private int _active = 1;

    /// <summary>
    ///     Initializes a new instance of the <see cref="AmbientDbTransactionScope" /> class.
    /// </summary>
    /// <param name="connection">The open relational database connection backing the outer transaction.</param>
    /// <param name="transaction">The active relational database transaction.</param>
    /// <param name="providerName">Optional provider identifier such as an Entity Framework Core provider name.</param>
    /// <param name="databaseKey">Optional normalized key identifying which database this transaction targets.</param>
    /// <param name="restoreAmbient">Callback restoring the previous ambient scope on deactivation.</param>
    internal AmbientDbTransactionScope(
        DbConnection connection,
        DbTransaction transaction,
        string? providerName,
        string? databaseKey,
        Action restoreAmbient)
    {
        Connection = connection;
        Transaction = transaction;
        ProviderName = providerName;
        DatabaseKey = databaseKey;
        _restoreAmbient = restoreAmbient;
    }

    /// <summary>
    ///     Gets the open relational database connection backing the active outer transaction.
    /// </summary>
    public DbConnection Connection { get; }

    /// <summary>
    ///     Gets the active outer relational database transaction.
    /// </summary>
    public DbTransaction Transaction { get; }

    /// <summary>
    ///     Gets the optional database provider name associated with the outer transaction.
    /// </summary>
    public string? ProviderName { get; }

    /// <summary>
    ///     Gets the optional normalized database key identifying which database this scope targets.
    /// </summary>
    public string? DatabaseKey { get; }

    /// <summary>
    ///     Gets a value indicating whether the outer transaction is still active and accepts enlisted work.
    /// </summary>
    public bool IsActive => Volatile.Read(ref _active) == 1;

    /// <summary>
    ///     Marks the ambient transaction scope inactive and restores the previous ambient scope.
    /// </summary>
    public void Deactivate()
    {
        if (Interlocked.Exchange(ref _active, 0) == 1)
        {
            _restoreAmbient();
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Deactivate();
    }
}
