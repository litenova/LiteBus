using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when a guard or shortcut denies a message and no refusal mapper supplies a value for the caller.
/// </summary>
/// <remarks>
///     <para>
///         A denial is a decision, not a fault, so it does not reach error handlers and is not reported as
///         <see cref="MediationOutcome.Failed" />. The mediation reports <see cref="MediationOutcome.Denied" />, completion
///         handlers observe the denial, and this exception then reaches the caller because a method that must return a
///         value has nothing to return.
///     </para>
///     <para>
///         An application that would rather hand the caller a denial value than raise registers an
///         <see cref="IMessageRefusalMapper{TMessage,TMessageResult}" />. The mapping then lives in one place instead of
///         in every guard, and a guard supplies only the reason and code it knows.
///     </para>
/// </remarks>
public sealed class LiteBusMessageDeniedException : Exception
{
    /// <summary>
    ///     Creates the exception for a message a guard or shortcut denied.
    /// </summary>
    /// <param name="messageType">The type of the message that was denied.</param>
    /// <param name="reason">The reason the guard or shortcut gave for denying the message.</param>
    /// <param name="code">The code the guard or shortcut supplied, when any.</param>
    /// <param name="deniedBy">The guard or shortcut that denied the message, when known.</param>
    public LiteBusMessageDeniedException(Type messageType, string reason, string? code = null, Type? deniedBy = null)
        : base(deniedBy is null
            ? $"Mediation of '{messageType?.Name}' was denied: {reason}"
            : $"Mediation of '{messageType?.Name}' was denied by '{deniedBy.Name}': {reason}")
    {
        MessageType = messageType;
        Reason = reason;
        Code = code;
        DeniedBy = deniedBy;
    }

    /// <summary>
    ///     Creates the exception for a fault a classifier recognized as a denial, keeping the fault as the inner exception.
    /// </summary>
    /// <param name="messageType">The type of the message that was denied.</param>
    /// <param name="reason">The reason the classifier gave for denying the message.</param>
    /// <param name="code">The code the classifier supplied, when any.</param>
    /// <param name="innerException">The fault the classifier recognized.</param>
    public LiteBusMessageDeniedException(Type messageType, string reason, string? code, Exception innerException)
        : base($"Mediation of '{messageType?.Name}' was denied: {reason}", innerException)
    {
        MessageType = messageType;
        Reason = reason;
        Code = code;
        DeniedBy = null;
    }

    /// <summary>
    ///     Creates the exception with the default denial message.
    /// </summary>
    public LiteBusMessageDeniedException()
        : base("Mediation was denied.")
    {
    }

    /// <summary>
    ///     Creates the exception with a message that describes the denial.
    /// </summary>
    /// <param name="message">The message that describes the denial.</param>
    public LiteBusMessageDeniedException(string message)
        : base(message)
    {
    }

    /// <summary>
    ///     Creates the exception with a denial message and the causing exception.
    /// </summary>
    /// <param name="message">The message that describes the denial.</param>
    /// <param name="innerException">The exception that caused the denial.</param>
    public LiteBusMessageDeniedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    ///     Gets the type of the message that was refused, when the denial came from a guard or a shortcut.
    /// </summary>
    /// <value>
    ///     The denied message type, or <see langword="null" /> when the exception was created with a plain message.
    /// </value>
    public Type? MessageType { get; }

    /// <summary>
    ///     Gets the reason the guard or shortcut gave for refusing the message.
    /// </summary>
    /// <value>
    ///     The reason given for the denial, or <see langword="null" /> when the exception was created with a
    ///     plain message.
    /// </value>
    public string? Reason { get; }

    /// <summary>
    ///     Gets the code the guard or shortcut supplied, when it supplied one.
    /// </summary>
    /// <value>
    ///     The code supplied with the denial, or <see langword="null" /> when none was supplied.
    /// </value>
    public string? Code { get; }

    /// <summary>
    ///     Gets the guard or shortcut that denied the message.
    /// </summary>
    /// <value>The concrete guard or shortcut type that denied the message, or <see langword="null" /> when unknown.</value>
    public Type? DeniedBy { get; }
}
