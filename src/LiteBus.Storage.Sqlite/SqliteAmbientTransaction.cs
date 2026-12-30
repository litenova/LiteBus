using System;
using System.Threading;
using LiteBus.Messaging.Abstractions;
using Microsoft.Data.Sqlite;

namespace LiteBus.Storage.Sqlite;

/// <summary>
///     Manages the ambient SQLite write transaction scope across nested mediation scopes and asynchronous flows.
/// </summary>
public static class SqliteAmbientTransaction
{
    private static readonly AsyncLocal<ScopeSlot?> FlowSlot = new();

    /// <summary>
    ///     Active ambient SQLite transaction scope for the current flow, or <see langword="null" /> when none is active.
    /// </summary>
    public static SqliteAmbientTransactionScope? Current
    {
        get
        {
            for (var context = AmbientExecutionContext.GetCurrentOrDefault(); context is not null; context = context.Parent)
            {
                if (context.Data.TryGet<SqliteAmbientTransactionScope>(out var contextScope) && contextScope.IsActive)
                {
                    return contextScope;
                }
            }

            if (FlowSlot.Value?.Current is { IsActive: true } slotScope)
            {
                return slotScope;
            }

            return null;
        }
    }

    /// <summary>
    ///     Initializes a mutable ambient slot in the current synchronous execution context before entering an
    ///     asynchronous begin operation.
    /// </summary>
    public static void EnsureFlowSlot()
    {
        AmbientDbTransaction.EnsureFlowSlot();

        if (FlowSlot.Value is null || FlowSlot.Value.Current is not { IsActive: true })
        {
            FlowSlot.Value = new ScopeSlot();
        }
    }

    /// <summary>
    ///     Starts a new active ambient SQLite transaction scope and returns it for deterministic deactivation and
    ///     disposal.
    /// </summary>
    /// <param name="connection">Open connection that owns <paramref name="transaction" />.</param>
    /// <param name="transaction">Active transaction that enlisted writes join.</param>
    /// <param name="scopeServices">Optional DI scope services of the outer transaction owner.</param>
    /// <param name="databaseKey">Optional normalized database key identifying which SQLite database the transaction belongs to.</param>
    /// <returns>The pushed <see cref="SqliteAmbientTransactionScope" />.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> or <paramref name="transaction" /> is <see langword="null" />.</exception>
    public static SqliteAmbientTransactionScope Push(
        SqliteConnection connection,
        SqliteTransaction transaction,
        IServiceProvider? scopeServices = null,
        string? databaseKey = null)
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(transaction);

        var slot = FlowSlot.Value;
        if (slot is null)
        {
            slot = new ScopeSlot();
            FlowSlot.Value = slot;
        }

        var previousSlotScope = slot.Current;
        var executionContext = AmbientExecutionContext.GetCurrentOrDefault();
        SqliteAmbientTransactionScope? previousContextScope = null;
        var hasPreviousContextScope = executionContext?.Data.TryGet(out previousContextScope) == true;

        var dbScope = AmbientDbTransaction.Push(
            connection,
            transaction,
            providerName: "Microsoft.EntityFrameworkCore.Sqlite",
            databaseKey: databaseKey);

        SqliteAmbientTransactionScope? scope = null;
        scope = new SqliteAmbientTransactionScope(
            connection,
            transaction,
            scopeServices,
            databaseKey,
            () =>
            {
                dbScope.Deactivate();

                if (ReferenceEquals(slot.Current, scope))
                {
                    slot.Current = previousSlotScope;
                }

                if (executionContext is not null && hasPreviousContextScope && previousContextScope is not null)
                {
                    executionContext.Data.Set(previousContextScope);
                }
            });

        slot.Current = scope;
        executionContext?.Data.Set(scope);
        return scope;
    }

    /// <summary>
    ///     Mutable holder stored inside <see cref="FlowSlot" /> so <see cref="Push" /> can publish across
    ///     <see langword="async" /> state machine boundaries back to the caller that invoked <see cref="EnsureFlowSlot" />.
    /// </summary>
    private sealed class ScopeSlot
    {
        /// <summary>
        ///     Active ambient scope held for the current flow.
        /// </summary>
        public SqliteAmbientTransactionScope? Current { get; set; }
    }
}
