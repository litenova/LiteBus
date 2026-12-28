using System;
using System.Diagnostics.CodeAnalysis;

namespace LiteBus.Messaging.Abstractions;

/// <summary>
///     Registers message and handler types for module builders at configuration time.
/// </summary>
/// <remarks>
///     Accepts handler types, message types, and open generic handler types. The registry builds the
///     descriptor form each registered type needs.
/// </remarks>
public interface IMessageWriter
{
    /// <summary>
    ///     Registers a handler type or a plain message type with the registry.
    /// </summary>
    /// <param name="type">
    ///     Type to register. A handler type builds handler descriptors linked to its message types. A plain
    ///     message type creates a message descriptor linked to handlers already registered.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="type" /> is <see langword="null" />.
    /// </exception>
    [RequiresUnreferencedCode("Handler and message registration inspects CLR types via reflection.")]
    void Register(
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors
            | DynamicallyAccessedMemberTypes.PublicMethods
            | DynamicallyAccessedMemberTypes.Interfaces)]
        Type type);

    /// <summary>
    ///     Registers a handler type under an explicit subscriber name.
    /// </summary>
    /// <param name="type">
    ///     Handler type to register. Its descriptors carry <paramref name="subscriberName" /> instead of
    ///     the name declared by <see cref="SubscriberNameAttribute" /> on the type.
    /// </param>
    /// <param name="subscriberName">
    ///     Stable subscriber name recorded in per-handler delivery and composition, such as the projection
    ///     name a projection module registers its adapter with.
    /// </param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="type" /> or <paramref name="subscriberName" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="NotSupportedException">
    ///     This writer cannot record explicit subscriber names. The default implementation throws.
    /// </exception>
    /// <remarks>
    ///     <para>
    ///         Registering the same handler type twice with the same name is a no-op. Registering it twice
    ///         with different names fails composition. The name follows the attribute rules: non-empty, at
    ///         most 200 characters, letters, digits, <c>.</c>, <c>-</c>, and <c>_</c> only.
    ///     </para>
    ///     <para>
    ///         The default implementation throws rather than dropping <paramref name="subscriberName" />.
    ///     </para>
    /// </remarks>
    [RequiresUnreferencedCode("Handler and message registration inspects CLR types via reflection.")]
    void Register(
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors
            | DynamicallyAccessedMemberTypes.PublicMethods
            | DynamicallyAccessedMemberTypes.Interfaces)]
        Type type,
        string subscriberName)
    {
        ArgumentNullException.ThrowIfNull(type);
        ArgumentNullException.ThrowIfNull(subscriberName);

        throw new NotSupportedException(
            $"This {nameof(IMessageWriter)} implementation does not record explicit subscriber names, so the name " +
            $"'{subscriberName}' for '{type.Name}' would be dropped. Implement Register(Type, string).");
    }

    /// <summary>
    ///     Registers a type found by assembly scan, not named by the composition code.
    /// </summary>
    /// <param name="type">Type discovered by the scan.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="type" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     <para>
    ///         Behaves exactly like <see cref="Register(Type)" /> and additionally records that nothing in the composition
    ///         code named this type. That distinction only matters for an open generic pipeline handler, which inserts
    ///         a stage into every message it fits: <c>RequireExplicitOpenGenerics</c> uses it to fail composition for
    ///         one that arrived through a scan, and the composition summary reports the closure count either way.
    ///     </para>
    ///     <para>
    ///         The default implementation delegates to <see cref="Register(Type)" /> and records no scan origin.
    ///     </para>
    /// </remarks>
    [RequiresUnreferencedCode("Handler and message registration inspects CLR types via reflection.")]
    void RegisterFromScan(
        [DynamicallyAccessedMembers(
            DynamicallyAccessedMemberTypes.PublicConstructors
            | DynamicallyAccessedMemberTypes.PublicMethods
            | DynamicallyAccessedMemberTypes.Interfaces)]
        Type type)
    {
        Register(type);
    }

    /// <summary>
    ///     Declares one metadata value for a message type, without a definition class.
    /// </summary>
    /// <param name="declaration">Message type the value covers, the type it is keyed by, and the value.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="declaration" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="NotSupportedException">
    ///     This writer cannot record declarations. The default implementation throws.
    /// </exception>
    /// <remarks>
    ///     Applied as a definition declaration is: the declaration written closer to the message wins. A
    ///     value declared against a marker interface is a default for the family, and a message stating
    ///     its own value keeps it. The default implementation throws rather than dropping the declaration.
    /// </remarks>
    void AddDeclaration(MessageDeclarationItem declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);

        throw new NotSupportedException(
            $"This {nameof(IMessageWriter)} implementation does not record declarations, so the declaration of "
            + $"'{declaration.DeclarationType.Name}' for '{declaration.MessageType.Name}' would be dropped. "
            + "Implement AddDeclaration, or declare the value with a definition class beside the message.");
    }

    /// <summary>
    ///     Declares one metadata value for a message type when none is recorded for the same message and value type.
    /// </summary>
    /// <param name="declaration">Message type the value covers, the type it is keyed by, and the value.</param>
    /// <returns>
    ///     <see langword="true" /> when recorded. <see langword="false" /> when a declaration for the same
    ///     message and value type is already recorded.
    /// </returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="declaration" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     Framework defaults use this so an explicit composition default stands: the method returns
    ///     <see langword="false" /> when a declaration is already present and never throws for a duplicate,
    ///     unlike <see cref="AddDeclaration" /> which reports a conflicting repeat. The recorded value is left
    ///     untouched when the method returns <see langword="false" />, even when it differs from
    ///     <paramref name="declaration" />.
    /// </remarks>
    bool TryAddDeclaration(MessageDeclarationItem declaration);

    /// <summary>
    ///     Declares one metadata value for a message type, overwriting any declaration already recorded for the same
    ///     message and value type.
    /// </summary>
    /// <param name="declaration">Message type the value covers, the type it is keyed by, and the value.</param>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="declaration" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="NotSupportedException">
    ///     This writer cannot record declarations. The default implementation throws.
    /// </exception>
    /// <remarks>
    ///     Deliberate override for the registration conflict rule: a conflicting repeat through
    ///     <see cref="AddDeclaration" /> fails composition naming both sources, while this method
    ///     overwrites the recorded value. The default implementation throws rather than dropping it.
    /// </remarks>
    void ReplaceDeclaration(MessageDeclarationItem declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);

        throw new NotSupportedException(
            $"This {nameof(IMessageWriter)} implementation does not record declarations, so the replacement of "
            + $"'{declaration.DeclarationType.Name}' for '{declaration.MessageType.Name}' would be dropped. "
            + "Implement ReplaceDeclaration, or declare the value with a definition class beside the message.");
    }
}
