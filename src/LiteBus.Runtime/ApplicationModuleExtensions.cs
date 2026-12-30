using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using LiteBus.Runtime.Abstractions;

namespace LiteBus.Runtime;

/// <summary>
///     Registers application modules on an <see cref="ILiteBusBuilder" />.
/// </summary>
/// <example>
///     Configure application modules during host composition:
///     <code>
///         builder.AddApplicationModule(new OrderApplicationModule());
///         builder.AddApplicationModulesFromAssembly(typeof(OrderApplicationModule).Assembly);
///     </code>
/// </example>
public static class ApplicationModuleExtensions
{
    /// <summary>
    ///     Adds an application module to the LiteBus composition.
    /// </summary>
    /// <typeparam name="TModule">The application module type, created with its parameterless constructor.</typeparam>
    /// <param name="builder">The builder that receives the module configuration.</param>
    /// <returns><paramref name="builder" />, for chaining.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder" /> is <see langword="null" />.</exception>
    public static ILiteBusBuilder AddApplicationModule<TModule>(this ILiteBusBuilder builder)
        where TModule : IApplicationModule, new()
    {
        ArgumentNullException.ThrowIfNull(builder);

        var module = new TModule();
        module.Configure(builder);
        return builder;
    }

    /// <summary>
    ///     Adds an application module instance to the LiteBus composition.
    /// </summary>
    /// <param name="builder">The builder that receives the module configuration.</param>
    /// <param name="module">The module instance to configure on <paramref name="builder" />.</param>
    /// <returns><paramref name="builder" />, for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="module" /> is <see langword="null" />.
    /// </exception>
    public static ILiteBusBuilder AddApplicationModule(this ILiteBusBuilder builder, IApplicationModule module)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(module);

        module.Configure(builder);
        return builder;
    }

    /// <summary>
    ///     Discovers and adds every application module in an assembly, in type-name order.
    /// </summary>
    /// <param name="builder">The builder that receives the module configuration.</param>
    /// <param name="assembly">The assembly to scan for <see cref="IApplicationModule" /> implementations.</param>
    /// <returns><paramref name="builder" />, for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    ///     <paramref name="builder" /> or <paramref name="assembly" /> is <see langword="null" />.
    /// </exception>
    /// <remarks>
    ///     Every non-abstract public or internal class implementing <see cref="IApplicationModule" /> with a
    ///     parameterless constructor is created and configured, ordered by full type name. Abstract classes, private
    ///     types and types without a parameterless constructor are skipped.
    /// </remarks>
    public static ILiteBusBuilder AddApplicationModulesFromAssembly(this ILiteBusBuilder builder, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(assembly);

        foreach (var moduleType in CollectApplicationModuleTypes(assembly))
        {
            var module = (IApplicationModule) Activator.CreateInstance(moduleType, nonPublic: true)!;
            module.Configure(builder);
        }

        return builder;
    }

    private static List<Type> CollectApplicationModuleTypes(Assembly assembly)
    {
        Type[] candidates;

        try
        {
            candidates = assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            candidates = (exception.Types ?? []).OfType<Type>().ToArray();
        }

        return candidates
            .Where(IsApplicationModuleCandidate)
            .OrderBy(static type => type.FullName ?? type.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsApplicationModuleCandidate(Type type)
    {
        if (!type.IsClass || type.IsAbstract)
        {
            return false;
        }

        if (!typeof(IApplicationModule).IsAssignableFrom(type))
        {
            return false;
        }

        if (!IsPublicOrInternal(type))
        {
            return false;
        }

        return type.GetConstructor(
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
            binder: null,
            Type.EmptyTypes,
            modifiers: null) is not null;
    }

    /// <summary>
    ///     Determines whether a type is public or internal, including nested public and nested internal types.
    /// </summary>
    /// <param name="type">The candidate type.</param>
    /// <returns><see langword="true" /> when the type is public or internal; otherwise, <see langword="false" />.</returns>
    /// <remarks>
    ///     Top-level types pass when they are public or internal. Nested types pass only when they are
    ///     nested public or nested internal and every declaring type is also public or internal.
    /// </remarks>
    private static bool IsPublicOrInternal(Type type)
    {
        if (type.IsNested)
        {
            if (!type.IsNestedPublic && !type.IsNestedAssembly)
            {
                return false;
            }

            return type.DeclaringType is not null && IsPublicOrInternal(type.DeclaringType);
        }

        return type.IsPublic || type.IsNotPublic;
    }
}
