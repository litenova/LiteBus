using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using LiteBus.Messaging.Abstractions;
using LiteBus.Messaging.Registry;
using LiteBus.Runtime.Abstractions.Exceptions;

namespace LiteBus.Messaging;

/// <summary>
///     Extension methods for <see cref="IRefusalWriter" /> exception-mapping discovery.
/// </summary>
public static class IRefusalWriterExtensions
{
    /// <summary>
    ///     Registers one refusal for every exception type in an assembly that carries
    ///     <see cref="RefusalMappingAttribute" />.
    /// </summary>
    /// <param name="writer">The refusal writer to populate.</param>
    /// <param name="assembly">The assembly to scan.</param>
    /// <param name="owner">The module or component registering the mappings, recorded for the composition model.</param>
    /// <returns>The same writer instance for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="writer" /> or <paramref name="assembly" /> is <see langword="null" />.
    /// </exception>
    /// <exception cref="ArgumentException"><paramref name="owner" /> is null, empty, or whitespace.</exception>
    /// <exception cref="LiteBusConfigurationException">
    ///     An attributed type does not derive from <see cref="Exception" />, or an attribute names an unknown
    ///     refusal kind.
    /// </exception>
    /// <remarks>
    ///     <para>
    ///         Equivalent to calling <see cref="IRefusalWriter.Map" /> for every attributed exception type found, and
    ///         recording the exception translation beside it: when the writer is the shared catalog the messaging
    ///         builder composed, the messaging module registers a translator for the collected translations at build,
    ///         so throwing an attributed exception ends the mediation as the declared refusal rather than as a fault.
    ///         Types without the attribute are skipped. Abstract and open generic exception types are skipped the
    ///         same way contract discovery skips unregistrable message shapes: neither can be thrown, so neither
    ///         needs a mapping. An identical repeat is a no-op and a conflicting repeat throws, following the
    ///         registry conflict rule.
    ///     </para>
    ///     <para>
    ///         The attribute on a type that is not an exception fails composition instead of being skipped: a
    ///         mapping on a message or handler type is a misplaced registration, and skipping it would lose the
    ///         refusal without telling anyone.
    ///     </para>
    /// </remarks>
    [RequiresUnreferencedCode("Scans assemblies for RefusalMappingAttribute-decorated exception types.")]
    public static IRefusalWriter AddFromAssembly(this IRefusalWriter writer, Assembly assembly, string owner)
    {
        ArgumentNullException.ThrowIfNull(writer);
        ArgumentNullException.ThrowIfNull(assembly);
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);

        foreach (var type in AssemblyTypeScanner.GetLoadableTypes(assembly))
        {
            var attribute = type.GetCustomAttribute<RefusalMappingAttribute>(false);

            if (attribute is null)
            {
                continue;
            }

            if (!typeof(Exception).IsAssignableFrom(type))
            {
                throw new LiteBusConfigurationException(
                    $"Type '{type.FullName ?? type.Name}' carries '{nameof(RefusalMappingAttribute)}' but does not derive from "
                    + $"'{nameof(Exception)}'. Apply the attribute to the exception type the failure escapes as.");
            }

            if (type.IsAbstract || type.ContainsGenericParameters)
            {
                continue;
            }

            var kind = ResolveKind(attribute.Kind, type);
            writer.Map(attribute.Code, kind, attribute.Title, attribute.Retryable, owner);

            if (writer is RefusalCatalog catalog)
            {
                catalog.RegisterExceptionTranslation(type, attribute.Code, kind, attribute.Title);
            }
        }

        return writer;
    }

    /// <summary>
    ///     Resolves a refusal kind name from <see cref="RefusalMappingAttribute.Kind" /> to its kind.
    /// </summary>
    /// <param name="kindName">The kind name the attribute carries.</param>
    /// <param name="exceptionType">The attributed exception type, named when the name is unknown.</param>
    /// <returns>The refusal kind the name denotes.</returns>
    /// <exception cref="LiteBusConfigurationException">The name denotes no refusal kind.</exception>
    private static RefusalKind ResolveKind(string kindName, Type exceptionType)
    {
        if (string.Equals(kindName, nameof(RefusalKind.Denied), StringComparison.Ordinal))
        {
            return RefusalKind.Denied;
        }

        if (string.Equals(kindName, nameof(RefusalKind.Invalid), StringComparison.Ordinal))
        {
            return RefusalKind.Invalid;
        }

        if (string.Equals(kindName, nameof(RefusalKind.Conflict), StringComparison.Ordinal))
        {
            return RefusalKind.Conflict;
        }

        if (string.Equals(kindName, nameof(RefusalKind.NotFound), StringComparison.Ordinal))
        {
            return RefusalKind.NotFound;
        }

        if (string.Equals(kindName, nameof(RefusalKind.Unavailable), StringComparison.Ordinal))
        {
            return RefusalKind.Unavailable;
        }

        throw new LiteBusConfigurationException(
            $"Exception '{exceptionType.FullName ?? exceptionType.Name}' names unknown refusal kind '{kindName}'. "
            + $"Use one of: {nameof(RefusalKind.Denied)}, {nameof(RefusalKind.Invalid)}, "
            + $"{nameof(RefusalKind.Conflict)}, {nameof(RefusalKind.NotFound)}, {nameof(RefusalKind.Unavailable)}.");
    }
}
