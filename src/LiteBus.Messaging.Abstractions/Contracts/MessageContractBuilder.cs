using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Captures contract registrations for deferred application to a live
///     <see cref="IMessageContractRegistry" />.
/// </summary>
/// <remarks>
///     Module builders capture registrations during configuration, before the live registry exists, and replay
///     them with <see cref="ApplyTo" /> when it does.
/// </remarks>
/// <example>
///     Capture registrations during builder configuration, then replay them against the live registry:
///     <code><![CDATA[
/// var builder = new MessageContractBuilder();
/// builder.Register<OrderPlaced>("orders.placed", 1);
/// builder.ApplyTo(registry);
/// ]]></code>
/// </example>
public sealed class MessageContractBuilder : IContractWriter
{
    private readonly List<PendingRegistration> _pending = [];

    /// <summary>
    ///     Whether any registrations have been captured.
    /// </summary>
    /// <value><see langword="true" /> when at least one registration was recorded; otherwise <see langword="false" />.</value>
    public bool HasRegistrations => _pending.Count > 0;

    /// <summary>
    ///     Registers <typeparamref name="TMessage" /> under the given durable contract name and version.
    /// </summary>
    /// <typeparam name="TMessage">The concrete message type to register.</typeparam>
    /// <param name="name">The stable contract name stored in inbox and outbox envelopes.</param>
    /// <param name="version">The positive contract version stored with the payload.</param>
    /// <returns>The writer so module builders can chain registrations.</returns>
    /// <exception cref="ArgumentException"><paramref name="name" /> is null, empty, or whitespace.</exception>
    /// <exception cref="ArgumentException"><typeparamref name="TMessage" /> contains generic type parameters.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="version" /> is less than 1.</exception>
    public IContractWriter Register<TMessage>(string name, int version = 1)
        where TMessage : notnull
    {
        return Register(typeof(TMessage), name, version);
    }

    /// <summary>
    ///     Registers <paramref name="messageType" /> under the given durable contract name and version. Use this
    ///     overload when the CLR type is not known at compile time.
    /// </summary>
    /// <param name="messageType">The concrete message type to register.</param>
    /// <param name="name">The stable contract name stored in inbox and outbox envelopes.</param>
    /// <param name="version">The positive contract version stored with the payload.</param>
    /// <returns>The writer so module builders can chain registrations.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="messageType" /> is <see langword="null" />.</exception>
    /// <exception cref="ArgumentException">
    ///     <paramref name="name" /> is null, empty, or whitespace, or <paramref name="messageType" /> contains
    ///     generic type parameters.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="version" /> is less than 1.</exception>
    public IContractWriter Register(
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicConstructors)]
        Type messageType,
        string name,
        int version = 1)
    {
        ArgumentNullException.ThrowIfNull(messageType);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        if (messageType.ContainsGenericParameters)
        {
            throw new ArgumentException(
                "message contracts must use a closed message type. Register each closed generic message shape with its own stable contract name and version.",
                nameof(messageType));
        }

        if (version <= 0)
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(version, 0, nameof(version));
        }

        _pending.Add(new PendingRegistration(messageType, name, version));
        return this;
    }

    /// <summary>
    ///     Scans <paramref name="assembly" /> for types decorated with <see cref="MessageContractAttribute" /> and
    ///     registers each one.
    /// </summary>
    /// <param name="assembly">The assembly to scan for <see cref="MessageContractAttribute" />.</param>
    /// <returns>The writer so module builders can chain registrations.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="assembly" /> is <see langword="null" />.</exception>
    [RequiresUnreferencedCode("Scans assemblies for MessageContractAttribute-decorated message types.")]
    public IContractWriter AddFromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        foreach (var type in AssemblyTypeScanner.GetLoadableTypes(assembly))
        {
            if (type is not { IsAbstract: false } || type.ContainsGenericParameters)
            {
                continue;
            }

            var attribute = type.GetCustomAttribute<MessageContractAttribute>(false);

            if (attribute is not null)
            {
                Register(type, attribute.Name, attribute.Version);
            }
        }

        return this;
    }

    /// <summary>
    ///     Replays all captured registrations against <paramref name="registry" />.
    /// </summary>
    /// <param name="registry">The live contract registry created during module build.</param>
    /// <exception cref="ArgumentNullException"><paramref name="registry" /> is <see langword="null" />.</exception>
    public void ApplyTo(IMessageContractRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);

        foreach (var pending in _pending)
        {
            registry.Register(pending.MessageType, pending.Name, pending.Version);
        }
    }

    /// <summary>
    ///     One deferred contract registration captured during builder configuration.
    /// </summary>
    /// <param name="MessageType">The CLR message type to register.</param>
    /// <param name="Name">The stable contract name.</param>
    /// <param name="Version">The positive contract version.</param>
    private sealed record PendingRegistration(Type MessageType, string Name, int Version);
}
