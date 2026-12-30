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
    private readonly SemaphoreSlim _operationGate = new(1, 1);

    private readonly object _deferredGate = new();

    private readonly List<Func<CancellationToken, Task>> _deferred = [];

    private readonly Action _restoreAmbient;

    private int _active = 1;

    private int _disposed;

    /// <summary>
    ///     Creates an active scope over an open connection and its transaction.
    /// </summary>
    /// <param name="connection">The open SQLite connection backing the outer transaction.</param>
    /// <param name="transaction">The active outer SQLite transaction.</param>
    /// <param name="scopeServices">Optional DI scope services associated with the outer transaction.</param>
    /// <param name="databaseKey">Optional normalized database key identifying the SQLite database.</param>
    /// <param name="restoreAmbient">Callback restoring the previous ambient scope on deactivation.</param>
    internal SqliteAmbientTransactionScope(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IServiceProvider? scopeServices,
        string? databaseKey,
        Action restoreAmbient)
    {
        Connection = connection;
        Transaction = transaction;
        ScopeServices = scopeServices;
        DatabaseKey = databaseKey;
        _restoreAmbient = restoreAmbient;
    }

    /// <summary>
    ///     Open connection backing the active outer transaction.
    /// </summary>
    public SqliteConnection Connection { get; }

    /// <summary>
    ///     Active outer SQLite transaction on <see cref="Connection" />.
    /// </summary>
    public SqliteTransaction Transaction { get; }

    /// <summary>
    ///     Outer scope service provider, or <see langword="null" /> when none was supplied.
    /// </summary>
    public IServiceProvider? ScopeServices { get; }

    /// <summary>
    ///     Normalized database key this scope targets, or <see langword="null" /> for any database.
    /// </summary>
    public string? DatabaseKey { get; }

    /// <summary>
    ///     Whether the outer transaction still accepts enlisted operations.
    /// </summary>
    public bool IsActive => Volatile.Read(ref _active) == 1;

    /// <summary>
    ///     Determines whether this ambient scope targets the same SQLite database as <paramref name="databaseKey" />.
    /// </summary>
    /// <param name="databaseKey">The normalized database key to compare against.</param>
    /// <returns>
    ///     <see langword="true" /> when either key is unset or both keys match; otherwise, <see langword="false" />.
    /// </returns>
    public bool MatchesDatabase(string? databaseKey)
    {
        return DatabaseKey is null
            || databaseKey is null
            || string.Equals(DatabaseKey, databaseKey, StringComparison.Ordinal);
    }

    /// <summary>
    ///     Serializes execution against the shared outer <see cref="SqliteConnection" /> and
    ///     <see cref="SqliteTransaction" /> across concurrent nested operations.
    /// </summary>
    /// <typeparam name="T">The result type returned by <paramref name="action" />.</typeparam>
    /// <param name="action">The operation to run exclusively on the active connection and transaction.</param>
    /// <param name="cancellationToken">Cancels waiting for the scope gate. Cancellation does not cancel <paramref name="action" /> once it starts.</param>
    /// <returns>The value returned by <paramref name="action" />.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action" /> is <see langword="null" />.</exception>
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
    /// <exception cref="ArgumentNullException"><paramref name="callback" /> is <see langword="null" />.</exception>
    /// <exception cref="InvalidOperationException">The ambient transaction scope is no longer active.</exception>
    public void OnAfterCompletion(Func<CancellationToken, Task> callback)
    {
        ArgumentNullException.ThrowIfNull(callback);

        lock (_deferredGate)
        {
            if (!IsActive || Volatile.Read(ref _disposed) != 0)
            {
                throw new InvalidOperationException(
                    "Cannot register a deferred callback on an inactive SQLite ambient transaction scope.");
            }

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
    /// <param name="cancellationToken">Token forwarded to each deferred callback. Cancelling it does not stop the drain; a callback that observes it faults and is reported after the drain finishes.</param>
    /// <returns>A task that completes when every deferred callback has finished.</returns>
    /// <remarks>
    ///     Every registered callback runs even when an earlier callback throws so no post-completion write is skipped.
    ///     When one or more callbacks fail, the failures are thrown after the drain finishes.
    /// </remarks>
    public async Task RunDeferredAfterCompletionAsync(CancellationToken cancellationToken = default)
    {
        List<Exception>? failures = null;

        while (true)
        {
            List<Func<CancellationToken, Task>> callbacks;
            lock (_deferredGate)
            {
                if (_deferred.Count == 0)
                {
                    break;
                }

                callbacks = [.. _deferred];
                _deferred.Clear();
            }

            foreach (var callback in callbacks)
            {
                try
                {
                    await callback(cancellationToken).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // Every deferred post-completion callback must run even when an earlier one fails.
                catch (Exception exception)
                {
                    failures ??= [];
                    failures.Add(exception);
                }
#pragma warning restore CA1031
            }
        }

        if (failures is { Count: 1 })
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failures[0]).Throw();
        }

        if (failures is { Count: > 1 })
        {
            throw new AggregateException(
                "One or more deferred SQLite post-completion callbacks failed.",
                failures);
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
