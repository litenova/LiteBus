using System;
using System.Collections.Generic;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Messaging.Holds;

/// <summary>
///     Turns a hold acquisition timeout into the conflict refusal the declaration named.
/// </summary>
/// <remarks>
///     <para>
///         A timeout raises <see cref="HoldConflictException" /> from the hold pre-handler, which never passes a
///         guard and therefore never becomes a denial on its own. This classifier recognizes it and ends the
///         mediation as a <see cref="Refusal" /> denial carrying the declaration's conflict refusal code, so
///         <c>TrySendAsync</c> reports it as a value, <c>SendAsync</c> raises the refusal exception, and the
///         refusal catalog maps it to a conflict answer.
///     </para>
///     <para>
///         The classifier is stateless and performs no I/O: it reads the code and message the exception already
///         carries.
///     </para>
/// </remarks>
public sealed class HoldConflictRefusalClassifier : IFaultRefusalClassifier
{
    /// <inheritdoc />
    public bool TryClassify(Exception exception, out Refusal refusal)
    {
        ArgumentNullException.ThrowIfNull(exception);

        refusal = default;

        foreach (var current in EnumerateExceptions(exception))
        {
            if (current is HoldConflictException conflict)
            {
                refusal = Refusal.Denied(conflict.Message, conflict.ConflictRefusalCode);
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
