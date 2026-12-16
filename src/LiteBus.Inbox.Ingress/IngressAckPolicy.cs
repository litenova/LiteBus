using System;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using LiteBus.Inbox.Abstractions.Exceptions;
using LiteBus.Messaging.Abstractions;

namespace LiteBus.Inbox.Ingress;

/// <summary>
///     Shared acknowledgement policy for transport inbox ingress consumers.
/// </summary>
public static class IngressAckPolicy
{
    /// <summary>
    ///     Determines whether a failed delivery should be requeued for retry when no shutdown token is known.
    /// </summary>
    /// <param name="exception">The exception thrown while accepting the delivery.</param>
    /// <param name="requeueOnFailure">A value indicating whether failed store writes should be requeued by the broker.</param>
    /// <returns><see langword="true" /> when the broker should requeue the message; otherwise <see langword="false" />.</returns>
    /// <remarks>
    ///     Storage failures and cancellations are treated as transient when no shutdown token is known, so a store
    ///     outage or an internal acceptance timeout requeues the delivery instead of discarding it. Poison failures
    ///     still discard. The inner exception chain is inspected as well, so a serializer that wraps a malformed
    ///     payload in <see cref="MessageSerializationException" /> still has the delivery discarded instead of
    ///     requeued forever.
    /// </remarks>
    public static bool ShouldRequeue(Exception exception, bool requeueOnFailure)
    {
        return ShouldRequeue(exception, requeueOnFailure, CancellationToken.None);
    }

    /// <summary>
    ///     Determines whether a failed delivery should be requeued for retry.
    /// </summary>
    /// <param name="exception">The exception thrown while accepting the delivery.</param>
    /// <param name="requeueOnFailure">A value indicating whether failed store writes should be requeued by the broker.</param>
    /// <param name="cancellationToken">The delivery token whose cancellation signals host shutdown rather than an internal acceptance timeout.</param>
    /// <returns><see langword="true" /> when the broker should requeue the message; otherwise <see langword="false" />.</returns>
    /// <remarks>
    ///     A cancellation observed while <paramref name="cancellationToken" /> is requested is shutdown, so the
    ///     delivery stays unacknowledged and the channel close follows broker-specific semantics instead of a
    ///     discard. A cancellation observed while that token is not requested is an internal timeout and requeues
    ///     like other transient failures, regardless of the token carried by the exception itself. Storage failures
    ///     such as <see cref="InboxStorageException" /> are transient outages and requeue, while poison failures
    ///     discard. The inner exception chain is inspected as well, so a serializer that wraps a malformed payload
    ///     in <see cref="MessageSerializationException" /> still has the delivery discarded instead of requeued
    ///     forever.
    /// </remarks>
    public static bool ShouldRequeue(Exception exception, bool requeueOnFailure, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (!requeueOnFailure)
        {
            return false;
        }

        exception = UnwrapException(exception);

        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is OperationCanceledException && cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            if (current is (
                MessageContractNotRegisteredException
                or InboxDispatchException
                or InboxIngressException
                or MessageSerializationException
                or InvalidOperationException
                or ArgumentException
                or FormatException
                or JsonException))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    ///     Unwraps reflection and aggregate wrappers so acknowledgement policy inspects the root failure.
    /// </summary>
    /// <param name="exception">The exception observed by the consumer.</param>
    /// <returns>The root exception thrown by inbox acceptance.</returns>
    public static Exception UnwrapException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        while (true)
        {
            switch (exception)
            {
                case TargetInvocationException target when target.InnerException is not null:
                    exception = target.InnerException;
                    continue;
                case AggregateException { InnerExceptions.Count: 1 } aggregate
                    when aggregate.InnerExceptions[0] is Exception singleInner:
                    exception = singleInner;
                    continue;
                default:
                    return exception;
            }
        }
    }
}
