using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Tracks an active outer SQLite write transaction across nested <see cref="AsyncLocal{T}" /> mediation scopes
///     so child scopes share the outer connection safely and defer non-enlisted follow-up writes until after the outer
///     transaction completes.
/// </summary>
public sealed class SqliteAmbientTransactionScope : IDisposable
{
    /// <summary>
    ///     Serializes statement execution on the shared <see cref="Connection" /> across concurrent nested operations.
    /// </summary>
    private readonly SemaphoreSlim _operationGate = new(1, 1);

    /// <summary>
    ///     Guards registration and draining of deferred post-completion callbacks.
    /// </summary>
    private readonly object _deferredGate = new();

    /// <summary>
    ///     Callbacks queued to run after the outer transaction completes and releases its write gate.
    /// </summary>
    private readonly List<Func<CancellationToken, Task>> _deferred = [];

    /// <summary>
    ///     Restores the previous ambient scope when this scope deactivates.
    /// </summary>
    private readonly Action _restoreAmbient;

    /// <summary>
    ///     Non-zero while this scope is active and accepts enlisted work.
    /// </summary>
    private int _active = 1;

    /// <summary>
    ///     Non-zero once <see cref="Dispose" /> has disposed the operation gate.
    /// </summary>
    private int _disposed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="SqliteAmbientTransactionScope" /> class.
    /// </summary>
    /// <param name="connection">The open SQLite connection backing the outer transaction.</param>
    /// <param name="transaction">The active outer SQLite transaction.</param>
    /// <param name="scopeServices">Optional DI scope services associated with the outer transaction.</param>
    /// <param name="restoreAmbient">Callback restoring the previous ambient scope on deactivation.</param>
    internal SqliteAmbientTransactionScope(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IServiceProvider? scopeServices,
        Action restoreAmbient)
    {
        Connection = connection;
        Transaction = transaction;
        ScopeServices = scopeServices;
        _restoreAmbient = restoreAmbient;
    }

    /// <summary>
    ///     Gets the open SQLite connection backing the active outer transaction.
    /// </summary>
    public SqliteConnection Connection { get; }

    /// <summary>
    ///     Gets the active outer SQLite transaction.
    /// </summary>
    public SqliteTransaction Transaction { get; }

    /// <summary>
    ///     Gets the outer DI scope service provider associated with the transaction, or <see langword="null" /> when
    ///     none was supplied.
    /// </summary>
    public IServiceProvider? ScopeServices { get; }

    /// <summary>
    ///     Gets a value indicating whether the outer transaction is still active and accepts enlisted operations.
    /// </summary>
    public bool IsActive => Volatile.Read(ref _active) == 1;

    /// <summary>
    ///     Serializes execution against the shared outer <see cref="SqliteConnection" /> and
    ///     <see cref="SqliteTransaction" /> across concurrent nested operations.
    /// </summary>
    /// <typeparam name="T">The result type returned by <paramref name="action" />.</typeparam>
    /// <param name="action">The operation to run exclusively on the active connection and transaction.</param>
    /// <param name="cancellationToken">A token used to cancel waiting on the scope gate.</param>
    /// <returns>The value returned by <paramref name="action" />.</returns>
    public async Task<T> RunExclusiveAsync<T>(
        Func<SqliteConnection, SqliteTransaction, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(action);

        await _operationGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            return await action(Connection, Transaction, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _operationGate.Release();
        }
    }

    /// <summary>
    ///     Registers a callback to run after the outer transaction completes and releases its SQLite write gate.
    /// </summary>
    /// <param name="callback">The asynchronous callback to execute after transaction completion.</param>
    public void OnAfterCompletion(Func<CancellationToken, Task> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        lock (_deferredGate)
        {
            _deferred.Add(callback);
        }
    }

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

    /// <summary>
    ///     Drains and executes all deferred callbacks registered through <see cref="OnAfterCompletion" /> in order.
    /// </summary>
    /// <param name="cancellationToken">A token forwarded to each deferred callback.</param>
    /// <returns>A task that completes when every deferred callback has finished.</returns>
    public async Task RunDeferredAfterCompletionAsync(CancellationToken cancellationToken = default)
    {
        List<Func<CancellationToken, Task>> callbacks;
        lock (_deferredGate)
        {
            if (_deferred.Count == 0)
            {
                return;
            }

            callbacks = [.. _deferred];
            _deferred.Clear();
        }

        foreach (var callback in callbacks)
        {
            await callback(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        Deactivate();

        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _operationGate.Dispose();
        }
    }
}
