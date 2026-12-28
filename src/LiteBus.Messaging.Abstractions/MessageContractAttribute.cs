using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Stable contract name and version for a message type, stored with inbox and outbox payloads.
/// </summary>
/// <remarks>
///     Register the type with <see cref="IContractWriter.AddFromAssembly" />,
///     <see cref="IContractWriterExtensions.RegisterFromAssembly(IContractWriter, System.Reflection.Assembly)" />,
///     or <see cref="IContractWriter.Register{TMessage}" /> during module configuration. Runtime assembly
///     scanning reads the attribute as well as compile-time analyzers. When an attribute and an explicit
///     registration both supply a contract, the name and version must match.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class MessageContractAttribute : Attribute
{
    /// <summary>
    ///     Creates a contract attribute with <paramref name="name" /> and <paramref name="version" />.
    /// </summary>
    /// <param name="name">Stable contract name persisted with the message payload.</param>
    /// <param name="version">Contract version persisted with the message payload. Default is <c>1</c>.</param>
    public MessageContractAttribute(string name, int version = 1)
    {
        Name = name;
        Version = version;
    }

    /// <summary>
    ///     Stable contract name persisted with the message payload.
    /// </summary>
    public string Name { get; }

    /// <summary>
    ///     Contract version persisted with the message payload. Default is <c>1</c>.
    /// </summary>
    public int Version { get; }
}
