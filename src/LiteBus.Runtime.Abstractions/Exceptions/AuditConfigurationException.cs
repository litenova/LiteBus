using System;

namespace LiteBus.Runtime.Abstractions.Exceptions;

/// <summary>
///     Thrown when auditing is enabled but cannot write: no audit trail is registered, or the feature is configured with no axis to audit.
/// </summary>
/// <remarks>
///     Raised for composition faults only. <c>AuditReasonMissingException</c> reports a missing reason in one
///     mediation, so catching configuration faults at startup does not also catch missing reasons.
/// </remarks>
public sealed class AuditConfigurationException : LiteBusConfigurationException
{
    /// <summary>
    ///     Creates an <see cref="AuditConfigurationException" /> with <paramref name="message" /> as its message.
    /// </summary>
    /// <param name="message">Text describing the audit configuration fault.</param>
    public AuditConfigurationException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates an <see cref="AuditConfigurationException" /> with <paramref name="message" /> and
    ///     <paramref name="innerException" /> as its cause.
    /// </summary>
    /// <param name="message">Text describing the audit configuration fault.</param>
    /// <param name="innerException">The underlying exception that caused the fault.</param>
    public AuditConfigurationException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}
