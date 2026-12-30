using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Names another assembly that registers this assembly's <see cref="MessageContractAttribute" /> types.
/// </summary>
/// <remarks>
///     For a contracts assembly that a composing module registers elsewhere. Analyzers LB1017 and LB1007
///     trust the named assembly for these types. The named assembly's own compilation reports any
///     contract of this assembly that it does not register.
/// </remarks>
/// <example>
///     <code>[assembly: MessageContractsRegisteredIn("Shop.Ordering")]</code>
/// </example>
[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true, Inherited = false)]
public sealed class MessageContractsRegisteredInAttribute : Attribute
{
    /// <summary>
    ///     Creates the attribute naming <paramref name="assemblyName" /> as the registering assembly.
    /// </summary>
    /// <param name="assemblyName">Simple name of the assembly that registers this assembly's contracts.</param>
    /// <exception cref="ArgumentException">
    ///     <paramref name="assemblyName" /> is <see langword="null" />, empty, or whitespace.
    /// </exception>
    public MessageContractsRegisteredInAttribute(string assemblyName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assemblyName);
        AssemblyName = assemblyName;
    }

    /// <summary>
    ///     Simple name of the assembly that registers this assembly's contracts.
    /// </summary>
    public string AssemblyName { get; }
}
