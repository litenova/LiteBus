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
    private readonly Action _restoreAmbient;

    private int _active = 1;

    /// <summary>
    ///     Creates an ambient transaction scope over the connection and transaction that own the outer transaction.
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
    ///     Gets the database provider name for the outer transaction, or <see langword="null" /> when the caller
    ///     supplied none.
    /// </summary>
    public string? ProviderName { get; }

    /// <summary>
    ///     Gets the normalized key identifying which database the outer transaction targets, or
    ///     <see langword="null" /> when the caller supplied none.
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
