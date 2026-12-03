using System;
using System.Reflection;
using LiteBus.Messaging.Abstractions;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Messaging;

/// <summary>
///     Resolves the stable subscriber name that per-handler outbox delivery records for an event handler.
/// </summary>
/// <remarks>
///     <para>
///         The name lives on the handler descriptor: the <see cref="SubscriberNameAttribute" /> name the
///         descriptor builders read from the handler type, or the explicit name passed when the handler type
///         was registered, such as the projection name a projection module registers its adapter with. A
///         handler whose descriptor names none is recorded under its full type name, exactly as before
///         subscriber names existed. The outbox envelope factory writes the resolved name and derives the
///         per-handler idempotency key and message identifier from it, while dispatch matches a recorded value
///         against both the subscriber name and the full type name, so an envelope written before the name was
///         adopted still reaches the handler.
///     </para>
/// </remarks>
public static class SubscriberNames
{
    /// <summary>
    ///     The maximum length of a subscriber name in characters.
    /// </summary>
    public const int MaxLength = 200;

    /// <summary>
    ///     Resolves the subscriber name recorded for a handler descriptor.
    /// </summary>
    /// <param name="descriptor">The handler descriptor carrying the registration's subscriber name.</param>
    /// <returns>
    ///     The descriptor's <see cref="IHandlerDescriptor.SubscriberName" />, or the handler's full type name
    ///     when the descriptor names none.
    /// </returns>
    public static string Resolve(IHandlerDescriptor descriptor)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        return descriptor.SubscriberName ?? FullNameOrName(descriptor.HandlerType);
    }

    /// <summary>
    ///     Determines whether a recorded handler value addresses a handler descriptor.
    /// </summary>
    /// <param name="descriptor">The handler descriptor carrying the registration's subscriber name.</param>
    /// <param name="recordedHandler">The handler value recorded on the envelope.</param>
    /// <returns>
    ///     <see langword="true" /> when the recorded value equals the descriptor's subscriber name or the
    ///     handler's full type name; otherwise <see langword="false" />.
    /// </returns>
    /// <remarks>
    ///     Both spellings are accepted because an envelope written before a subscriber name was adopted carries
    ///     the full type name, while an envelope written after carries the subscriber name. Adopt the name
    ///     first, deploy, let the old envelopes drain, and only then rename the class.
    /// </remarks>
    public static bool Matches(IHandlerDescriptor descriptor, string? recordedHandler)
    {
        ArgumentNullException.ThrowIfNull(descriptor);

        if (recordedHandler is null)
        {
            return false;
        }

        return string.Equals(recordedHandler, Resolve(descriptor), StringComparison.Ordinal) ||
            string.Equals(recordedHandler, FullNameOrName(descriptor.HandlerType), StringComparison.Ordinal);
    }

    /// <summary>
    ///     Validates the subscriber name declared on a handler type.
    /// </summary>
    /// <param name="handlerType">The handler type.</param>
    /// <exception cref="LiteBusConfigurationException">
    ///     The declared name is empty, longer than <see cref="MaxLength" /> characters, or uses characters outside
    ///     letters, digits, <c>.</c>, <c>-</c> and <c>_</c>.
    /// </exception>
    /// <remarks>
    ///     A handler without the attribute is valid: it is recorded under its full type name, which keeps whatever
    ///     characters the type name holds.
    /// </remarks>
    public static void ThrowIfInvalid(Type handlerType)
    {
        ArgumentNullException.ThrowIfNull(handlerType);

        var name = GetDeclaredName(handlerType);

        if (name is null || IsValidName(name))
        {
            return;
        }

        throw ForInvalidName(handlerType, name);
    }

    /// <summary>
    ///     Validates an explicit subscriber name passed when a handler type was registered.
    /// </summary>
    /// <param name="handlerType">The handler type the name is registered for.</param>
    /// <param name="subscriberName">The explicit subscriber name to validate.</param>
    /// <exception cref="LiteBusConfigurationException">
    ///     The name is empty, longer than <see cref="MaxLength" /> characters, or uses characters outside letters,
    ///     digits, <c>.</c>, <c>-</c> and <c>_</c>.
    /// </exception>
    /// <remarks>
    ///     Applies the same rules as the attribute validation, so a name supplied at registration and a name
    ///     declared on the handler type fail composition with the same category.
    /// </remarks>
    public static void ThrowIfInvalid(Type handlerType, string subscriberName)
    {
        ArgumentNullException.ThrowIfNull(handlerType);
        ArgumentNullException.ThrowIfNull(subscriberName);

        if (IsValidName(subscriberName))
        {
            return;
        }

        throw ForInvalidName(handlerType, subscriberName);
    }

    /// <summary>
    ///     Reads the subscriber name declared on a handler type without constructing the attribute.
    /// </summary>
    /// <param name="handlerType">The handler type.</param>
    /// <returns>The declared name, or <see langword="null" /> when the handler carries no attribute.</returns>
    /// <remarks>
    ///     Reads attribute data instead of constructing the attribute so an empty declared name does not surface
    ///     as an <see cref="ArgumentException" /> from reflection here: the descriptor carries the raw value and
    ///     the subscriber name validation reports it with its context.
    /// </remarks>
    internal static string? DeclaredName(Type handlerType)
    {
        foreach (var attribute in handlerType.GetCustomAttributesData())
        {
            if (attribute.AttributeType == typeof(SubscriberNameAttribute) &&
                attribute.ConstructorArguments.Count == 1)
            {
                return attribute.ConstructorArguments[0].Value as string;
            }
        }

        return null;
    }

    /// <summary>
    ///     Reads the subscriber name declared on a handler type.
    /// </summary>
    /// <param name="handlerType">The handler type.</param>
    /// <returns>The declared name, or <see langword="null" /> when the handler carries no attribute.</returns>
    /// <exception cref="LiteBusConfigurationException">The declared name is empty.</exception>
    /// <remarks>
    ///     The attribute constructor rejects an empty name with an <see cref="ArgumentException" />, which surfaces
    ///     here when reflection instantiates it. It is translated to <see cref="LiteBusConfigurationException" />
    ///     so every invalid subscriber name fails composition with the same category.
    /// </remarks>
    private static string? GetDeclaredName(Type handlerType)
    {
        try
        {
            return handlerType.GetCustomAttribute<SubscriberNameAttribute>(inherit: false)?.Name;
        }
        catch (ArgumentException exception)
        {
            throw new LiteBusConfigurationException(
                $"Handler '{FullNameOrName(handlerType)}' declares an invalid subscriber name: " +
                "the name must be non-empty.",
                exception);
        }
    }

    /// <summary>
    ///     Creates the configuration exception for a subscriber name that breaks the length or character rules.
    /// </summary>
    /// <param name="handlerType">The handler type the name belongs to.</param>
    /// <param name="name">The invalid subscriber name.</param>
    /// <returns>The exception describing the broken rule.</returns>
    private static LiteBusConfigurationException ForInvalidName(Type handlerType, string name)
    {
        return new LiteBusConfigurationException(
            $"Handler '{FullNameOrName(handlerType)}' declares an invalid subscriber name '{name}': " +
            $"the name must be non-empty, at most {MaxLength} characters, and use only letters, digits, '.', '-' and '_'.");
    }

    /// <summary>
    ///     Determines whether a subscriber name uses only the permitted length and characters.
    /// </summary>
    /// <param name="name">The subscriber name to check.</param>
    /// <returns>
    ///     <see langword="true" /> when the name is non-empty, at most <see cref="MaxLength" /> characters, and uses
    ///     only letters, digits, <c>.</c>, <c>-</c> and <c>_</c>; otherwise <see langword="false" />.
    /// </returns>
    private static bool IsValidName(string name)
    {
        if (name.Length == 0 || name.Length > MaxLength)
        {
            return false;
        }

        for (var index = 0; index < name.Length; index++)
        {
            var character = name[index];

            if (character is '.' or '-' or '_' || char.IsLetterOrDigit(character))
            {
                continue;
            }

            return false;
        }

        return true;
    }

    /// <summary>
    ///     Returns the full type name of a handler, falling back to the simple name when the runtime reports none.
    /// </summary>
    /// <param name="handlerType">The handler type.</param>
    /// <returns>The full type name, or the simple name when the full name is unavailable.</returns>
    private static string FullNameOrName(Type handlerType)
    {
        return handlerType.FullName ?? handlerType.Name;
    }
}
