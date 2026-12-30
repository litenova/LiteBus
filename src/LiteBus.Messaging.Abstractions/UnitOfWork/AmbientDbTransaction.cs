using System;
using System.Data.Common;
using System.Threading;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Manages the provider-agnostic ambient relational database transaction scope across nested mediation scopes
///     and asynchronous flows.
/// </summary>
public static class AmbientDbTransaction
{
    private static readonly AsyncLocal<ScopeSlot?> FlowSlot = new();

    /// <summary>
    ///     Gets the currently active ambient database transaction scope, or <see langword="null" /> when none is active.
    /// </summary>
    public static AmbientDbTransactionScope? Current
    {
        get
        {
            for (var context = AmbientExecutionContext.GetCurrentOrDefault(); context is not null; context = context.Parent)
            {
                if (context.Data.TryGet<AmbientDbTransactionScope>(out var contextScope) && contextScope.IsActive)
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
    ///     Ensures the async-local slot exists so <see cref="Push" /> can publish the ambient scope across async
    ///     state machine boundaries to the caller that invoked this method.
    /// </summary>
    public static void EnsureFlowSlot()
    {
        if (FlowSlot.Value is null || FlowSlot.Value.Current is not { IsActive: true })
        {
            FlowSlot.Value = new ScopeSlot();
        }
    }

    /// <summary>
    ///     Starts a new active ambient relational database transaction scope and returns it for deterministic
    ///     deactivation and disposal.
    /// </summary>
    /// <param name="connection">The open relational database connection owning the transaction.</param>
    /// <param name="transaction">The active relational database transaction.</param>
    /// <param name="providerName">Optional provider identifier such as an Entity Framework Core provider name.</param>
    /// <param name="databaseKey">Optional normalized database key identifying which database the transaction targets.</param>
    /// <returns>The pushed <see cref="AmbientDbTransactionScope" />.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="connection" /> or <paramref name="transaction" /> is <see langword="null" />.</exception>
    public static AmbientDbTransactionScope Push(
        DbConnection connection,
        DbTransaction transaction,
        string? providerName = null,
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
        AmbientDbTransactionScope? previousContextScope = null;
        var hasPreviousContextScope = executionContext?.Data.TryGet(out previousContextScope) == true;

        AmbientDbTransactionScope? scope = null;
        scope = new AmbientDbTransactionScope(
            connection,
            transaction,
            providerName,
            databaseKey,
            () =>
            {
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
        ///     Holds the active ambient scope for the slot, or <see langword="null" /> when no scope is active.
        /// </summary>
        public AmbientDbTransactionScope? Current { get; set; }
    }
}
