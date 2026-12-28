using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Supplies the type, member name, and nesting depth when an <see cref="IMessageSampleValueProvider" />
///     creates a sample value.
/// </summary>
/// <param name="TargetType">The CLR type being sampled.</param>
/// <param name="MemberName">The property or parameter name being populated, or <see langword="null" /> when no member is being populated.</param>
/// <param name="Depth">The current nesting depth while the sample value is created.</param>
/// <param name="CreateNestedSample">
///     Creates a nested sample of the requested type within the same sample creation.
/// </param>
public sealed record MessageSampleContext(
    Type TargetType,
    string? MemberName,
    int Depth,
    Func<Type, object?> CreateNestedSample);
