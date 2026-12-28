using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Thrown when a message contract cannot be resolved.
/// </summary>
[Serializable]
public sealed class MessageContractNotRegisteredException : Exception
{
    /// <summary>
    ///     Creates the exception for a CLR type with no contract registration.
    /// </summary>
    /// <param name="messageType">The CLR message type that has no contract registration.</param>
    public MessageContractNotRegisteredException(Type messageType)
        : base(
            $"Message type '{messageType.FullName ?? messageType.Name}' has no contract registration. " +
            "Register it with Contracts.Register<T>() or apply [MessageContract] and call Contracts.RegisterFromAssembly().")
    {
        MessageType = messageType;
    }

    /// <summary>
    ///     Creates the exception for a persisted contract with no CLR type registration.
    /// </summary>
    /// <param name="contractName">The stable contract name that has no CLR type registration.</param>
    /// <param name="contractVersion">The contract version that has no CLR type registration.</param>
    public MessageContractNotRegisteredException(string contractName, int contractVersion)
        : base(
            $"Message contract '{contractName}' version {contractVersion} has no CLR type registration. " +
            "Register the type with Contracts.Register<T>() using the same contract name and version.")
    {
        ContractName = contractName;
        ContractVersion = contractVersion;
    }

    /// <summary>
    ///     Gets the unresolved CLR message type.
    /// </summary>
    /// <value>
    ///     The unresolved CLR type, or <see langword="null" /> when the exception was created for a persisted
    ///     contract name and version.
    /// </value>
    public Type? MessageType { get; }

    /// <summary>
    ///     Gets the unresolved contract name.
    /// </summary>
    /// <value>
    ///     The unresolved contract name, or <see langword="null" /> when the exception was created for a CLR
    ///     type.
    /// </value>
    public string? ContractName { get; }

    /// <summary>
    ///     Gets the unresolved contract version.
    /// </summary>
    /// <value>
    ///     The unresolved contract version, or <see langword="null" /> when the exception was created for a CLR
    ///     type.
    /// </value>
    public int? ContractVersion { get; }
}
