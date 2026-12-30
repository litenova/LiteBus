using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     A message payload could not be serialized or deserialized.
/// </summary>
[Serializable]
public sealed class MessageSerializationException : Exception
{
    /// <summary>
    ///     Creates the exception for a CLR message type that failed to serialize or deserialize.
    /// </summary>
    /// <param name="messageType">CLR message type in the failed operation.</param>
    /// <param name="operation">Failed operation, named in the exception message.</param>
    /// <param name="innerException">Exception raised by the serializer.</param>
    public MessageSerializationException(Type messageType, string operation, Exception innerException)
        : base(BuildMessage(messageType.FullName ?? messageType.Name, null, null, operation), innerException)
    {
        MessageType = messageType;
        Operation = operation;
    }

    /// <summary>
    ///     Creates the exception for a persisted contract that failed to serialize or deserialize.
    /// </summary>
    /// <param name="contractName">Stable contract name in the failed operation.</param>
    /// <param name="contractVersion">Contract version in the failed operation.</param>
    /// <param name="operation">Failed operation, named in the exception message.</param>
    /// <param name="innerException">Exception raised by the serializer.</param>
    public MessageSerializationException(
        string contractName,
        int contractVersion,
        string operation,
        Exception innerException)
        : base(BuildMessage(null, contractName, contractVersion, operation), innerException)
    {
        ContractName = contractName;
        ContractVersion = contractVersion;
        Operation = operation;
    }

    /// <summary>
    ///     CLR message type in the failed operation, or <see langword="null" /> for a persisted contract.
    /// </summary>
    public Type? MessageType { get; }

    /// <summary>
    ///     Stable contract name in the failed operation, or <see langword="null" /> for a CLR message type.
    /// </summary>
    public string? ContractName { get; }

    /// <summary>
    ///     Contract version in the failed operation, or <see langword="null" /> for a CLR message type.
    /// </summary>
    public int? ContractVersion { get; }

    /// <summary>
    ///     Failed operation, named in the exception message.
    /// </summary>
    public string Operation { get; }

    private static string BuildMessage(
        string? messageTypeName,
        string? contractName,
        int? contractVersion,
        string operation)
    {
        if (!string.IsNullOrWhiteSpace(contractName) && contractVersion is not null)
        {
            return $"Contract '{contractName}' version {contractVersion} could not be {operation}.";
        }

        return $"Message type '{messageTypeName}' could not be {operation}.";
    }
}
