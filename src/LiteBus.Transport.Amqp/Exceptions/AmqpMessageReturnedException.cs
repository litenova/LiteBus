using System;

namespace LiteBus.Transport.Amqp.Exceptions;

/// <summary>
///     Thrown when the broker returns a mandatory AMQP publication as unroutable.
/// </summary>
public sealed class AmqpMessageReturnedException : Exception
{
    /// <summary>
    ///     Creates an exception for a mandatory publication returned as unroutable by the broker.
    /// </summary>
    /// <param name="message">Description of the returned publication.</param>
    /// <param name="exchange">Exchange the returned message was published to.</param>
    /// <param name="routingKey">Routing key used when the message was published.</param>
    /// <param name="replyCode">AMQP reason code supplied by the broker for the return.</param>
    /// <param name="replyText">Return reason supplied by the broker.</param>
    /// <param name="innerException">Client exception that reported the return, when there is one.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="message" />, <paramref name="exchange" />, <paramref name="routingKey" />, or
    ///     <paramref name="replyText" /> is <see langword="null" />.
    /// </exception>
    public AmqpMessageReturnedException(
        string message,
        string exchange,
        string routingKey,
        ushort replyCode,
        string replyText,
        Exception? innerException = null)
        : base(message, innerException)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentNullException.ThrowIfNull(exchange);
        ArgumentNullException.ThrowIfNull(routingKey);
        ArgumentNullException.ThrowIfNull(replyText);
        Exchange = exchange;
        RoutingKey = routingKey;
        ReplyCode = replyCode;
        ReplyText = replyText;
    }

    /// <summary>
    ///     Exchange the returned message was published to.
    /// </summary>
    public string Exchange { get; }

    /// <summary>
    ///     Routing key used when the message was published.
    /// </summary>
    public string RoutingKey { get; }

    /// <summary>
    ///     AMQP reason code supplied by the broker for the return.
    /// </summary>
    public ushort ReplyCode { get; }

    /// <summary>
    ///     Return reason supplied by the broker.
    /// </summary>
    public string ReplyText { get; }
}
