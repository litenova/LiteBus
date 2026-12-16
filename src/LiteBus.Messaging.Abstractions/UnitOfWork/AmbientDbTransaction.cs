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
    /// <summary>
    ///     Stores a mutable scope slot inside the execution context so asynchronous begin methods can publish back to
    ///     their synchronous caller when the slot was initialized before awaiting.
    /// </summary>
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
    ///     Initializes a mutable ambient slot in the current synchronous execution context before entering an
    ///     asynchronous begin operation.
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
        ///     Gets or sets the active ambient scope for the slot.
        /// </summary>
        public AmbientDbTransactionScope? Current { get; set; }
    }
}
