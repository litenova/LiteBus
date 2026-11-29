using System;
using System.Collections.Generic;
using System.Data.Common;
using LiteBus.Messaging.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace LiteBus.Commands.Storage.EntityFrameworkCore;

/// <summary>
///     Turns an Entity Framework Core optimistic concurrency or database serialization conflict into a denial refusal.
/// </summary>
/// <remarks>
///     <para>
///         An entity changed by another writer after a handler read it fails <c>SaveChangesAsync</c> with
///         <see cref="DbUpdateConcurrencyException" />, or fails commit with a provider serialization or deadlock error.
///         Registered through <c>MessageModuleBuilder.UseFaultRefusalClassifier</c>, this classifier ends the mediation as
///         a <see cref="Refusal" /> denial carrying <see cref="ConcurrencyConflictCode" /> so callers can reload and retry.
///     </para>
/// </remarks>
public sealed class EfCoreConcurrencyRefusalClassifier : IFaultRefusalClassifier
{
    /// <summary>
    ///     The refusal code reported for an Entity Framework Core concurrency conflict.
    /// </summary>
    public const string ConcurrencyConflictCode = ConcurrencyRefusalCodes.Conflict;

    /// <inheritdoc />
    public bool TryClassify(Exception exception, out Refusal refusal)
    {
        ArgumentNullException.ThrowIfNull(exception);

        refusal = default;

        foreach (var current in EnumerateExceptions(exception))
        {
            if (current is DbUpdateConcurrencyException)
            {
                refusal = Refusal.Denied(
                    "The entity was changed by another writer; reload it and retry the command.",
                    ConcurrencyConflictCode);
                return true;
            }

            if (current is DbException databaseError && MediationExceptionFilters.IsConcurrencyConflict(databaseError))
            {
                refusal = Refusal.Denied(
                    "The transaction conflicted with a concurrent database writer; reload and retry the command.",
                    ConcurrencyConflictCode);
                return true;
            }
        }

        return false;
    }

    /// <summary>
    ///     Enumerates an exception, its inner exceptions, and every exception an <see cref="AggregateException" />
    ///     carries, depth first.
    /// </summary>
    /// <param name="exception">The exception to start from.</param>
    /// <returns>Every exception reachable from <paramref name="exception" />.</returns>
    private static IEnumerable<Exception> EnumerateExceptions(Exception exception)
    {
        var pending = new Stack<Exception>();
        pending.Push(exception);

        while (pending.Count > 0)
        {
            var current = pending.Pop();
            yield return current;

            if (current is AggregateException aggregate)
            {
                for (var index = aggregate.InnerExceptions.Count - 1; index >= 0; index--)
                {
                    pending.Push(aggregate.InnerExceptions[index]);
                }
            }
            else if (current.InnerException is { } inner)
            {
                pending.Push(inner);
            }
        }
    }
}
