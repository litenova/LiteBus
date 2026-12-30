using System;

namespace LiteBus.Transport.Abstractions;

/// <summary>
///     Thrown when a transport delivery is missing required LiteBus header metadata.
/// </summary>
public sealed class TransportHeaderMappingException : Exception
{
    /// <summary>
    ///     Creates an exception for a transport delivery that is missing required LiteBus header metadata.
    /// </summary>
    /// <param name="message">Description of the missing or invalid header.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public TransportHeaderMappingException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates a header mapping exception naming the header that was missing or invalid.
    /// </summary>
    /// <param name="headerName">Name of the header that was missing or invalid.</param>
    /// <param name="message">Description of the header mapping failure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public TransportHeaderMappingException(string headerName, string message)
        : base(message)
    {
        HeaderName = headerName;
    }

    /// <summary>
    ///     Creates a header mapping exception with an inner exception that caused the failure.
    /// </summary>
    /// <param name="message">Description of the header mapping failure.</param>
    /// <param name="innerException">Exception that caused this mapping failure.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is <see langword="null" />.</exception>
    public TransportHeaderMappingException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    ///     Name of the transport header that was missing or invalid, when known.
    /// </summary>
    public string? HeaderName { get; }

    /// <summary>
    ///     Creates an exception for a required header that the publisher did not supply.
    /// </summary>
    /// <param name="headerName">Name of the required header that is absent.</param>
    /// <returns>A transport header mapping exception naming the missing header.</returns>
    public static TransportHeaderMappingException MissingRequiredHeader(string headerName)
    {
        return new TransportHeaderMappingException(
            headerName,
            $"Transport header '{headerName}' is required but missing or empty on the delivery. " +
            $"Publishers must set '{headerName}' when sending through ITransportPublisher, " +
            "TransportOutboxDispatcher, TransportInboxDispatcher, or an equivalent transport adapter.");
    }

    /// <summary>
    ///     Creates an exception for a required header whose value is invalid.
    /// </summary>
    /// <param name="headerName">Name of the required header with an invalid value.</param>
    /// <param name="detail">Validation detail describing the invalid value.</param>
    /// <returns>A transport header mapping exception naming the invalid header.</returns>
    public static TransportHeaderMappingException InvalidRequiredHeader(string headerName, string detail)
    {
        return new TransportHeaderMappingException(
            headerName,
            $"Transport header '{headerName}' is invalid: {detail} " +
            $"Publishers must set '{headerName}' correctly when sending through ITransportPublisher, " +
            "TransportOutboxDispatcher, TransportInboxDispatcher, or an equivalent transport adapter.");
    }
}
