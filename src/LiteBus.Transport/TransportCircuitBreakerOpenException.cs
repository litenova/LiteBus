using System;

namespace LiteBus.Transport;

/// <summary>
///     Raised when a transport circuit breaker rejects an operation because recent broker failures opened the circuit.
/// </summary>
public class TransportCircuitBreakerOpenException : Exception
{
    /// <summary>
    ///     Creates the exception raised when a transport circuit breaker is open.
    /// </summary>
    public TransportCircuitBreakerOpenException()
        : base("The transport circuit breaker is open because recent broker operations failed.")
    {
    }
}
