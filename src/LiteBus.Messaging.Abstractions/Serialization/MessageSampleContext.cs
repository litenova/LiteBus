using System;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Provides contextual information when an <see cref="IMessageSampleValueProvider" /> creates a sample value.
/// </summary>
/// <param name="TargetType">The CLR type being sampled.</param>
/// <param name="MemberName">The optional property or parameter name being populated.</param>
/// <param name="Depth">The current nesting depth of sample creation.</param>
/// <param name="CreateNestedSample">Callback that delegates nested member creation back to the sample factory.</param>
public sealed record MessageSampleContext(
    Type TargetType,
    string? MemberName,
    int Depth,
    Func<Type, object?> CreateNestedSample);
